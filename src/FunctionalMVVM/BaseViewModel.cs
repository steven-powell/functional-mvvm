#region License
// MIT License

// Copyright(c) 2020 Steven Leonard Powell

// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:

// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.

// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
#endregion

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using FunctionalMVVM.Extensions;

namespace FunctionalMVVM
{
	/// <summary>
	/// Base class for view models. Properties keep their values with Get and Set, which raises PropertyChanged, and can be calculated from other properties with Define and Compute.
	/// </summary>
	public abstract class BaseViewModel : INotifyPropertyChanged, INotifyDataErrorInfo, IDisposable
	{
		/// <summary>Raised when the value of a property changes.</summary>
		public event PropertyChangedEventHandler PropertyChanged;
        /// <summary>Raised after a property, or the whole object when the name is empty, has been validated and has errors or has just lost them.</summary>
        public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;

        /// <summary>
        /// Get the value of <paramref name="memberName"/>.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="defaultValue"></param>
        /// <param name="memberName"></param>
        /// <returns></returns>
        protected T Get<T>(T defaultValue = default, [CallerMemberName] string memberName = null)
		{
			// a Compute function is running: this read is one of the things it depends on.
			var recorder = _recorder;
			if (recorder != null)
				recorder.Track(this, memberName);

			object value;
			if (_currentValues.TryGetValue(memberName, out value))
			{
				if (recorder != null)
				{
					var collection = value as INotifyCollectionChanged;
					if (collection != null)
						recorder.Track(collection);
				}
				return (T)value;
			}
			else
				return defaultValue;
		}

		/// <summary>
		/// Version of Get that returns an <see cref="ObservableCollection{T}"/>. If not initialized then it creates the collection.
		/// Declaring a setter is optional.
		/// </summary>
		/// <typeparam name="T"></typeparam>
		/// <param name="memberName"></param>
		/// <returns></returns>
		protected ObservableCollection<T> GetCollection<T>([CallerMemberName] string memberName = null)
        {
			var collection = Get(default(ObservableCollection<T> ), memberName);
			if(collection == null)
            {
				collection = new ObservableCollection<T>();
				_currentValues[memberName] = collection;
				_recorder?.Track(collection);
			}
			return collection;
        }

		/// <summary>
		/// Set the value of <paramref name="memberName"/> to <paramref name="value"/> and invoke the PropertyChanged event.
		/// If <paramref name="memberName"/> was defined with a write back function then <paramref name="value"/> is passed to that function instead
		/// and the member takes whatever value its expression calculates afterwards.
		/// </summary>
		/// <param name="value"></param>
		/// <param name="memberName"></param>
		protected void Set(object value, [CallerMemberName] string memberName = null)
		{
			// a Set made on another thread is brought over to the thread the view model belongs to.
			if (_context != null && Environment.CurrentManagedThreadId != _threadId)
				SendSet(value, memberName);
			else
				SetOnOwnThread(value, memberName);
		}

		private void SendSet(object value, string memberName)
			=> _context.Send(state => SetOnOwnThread(value, memberName), null);

		private void SetOnOwnThread(object value, string memberName)
		{
			Action<object> writer;
			if (_writers.TryGetValue(memberName, out writer))
				writer(value);
			else
				SetCore(value, memberName);
		}

		private void SetCore(object value, string memberName)
		{
			var recorder = _recorder;
			if (recorder == null)
			{
				StoreAndNotify(value, memberName);
				return;
			}

			// a Compute function is running and has set something. What the validation rules and PropertyChanged handlers read isn't part of that function.
			_recorder = null;
			try
			{
				StoreAndNotify(value, memberName);
			}
			finally
			{
				_recorder = recorder;
			}
		}

		private void StoreAndNotify(object value, string memberName)
		{
			object currentValue;
			var hadValue = _currentValues.TryGetValue(memberName, out currentValue);
			_currentValues[memberName] = value;

			// validate first so PropertyChanged handlers see up to date errors.
			RunValidation(memberName);
			RunValidation(string.Empty);

			// a first Set always notifies: the getter was returning its default, which we can't compare against.
			if (!hadValue || !Equals(value, currentValue))
				NotifyChanged(memberName);
		}

		/// <summary>
		/// Invokes the PropertyChanged event for <paramref name="memberName"/>. Set does this already; it's here for members that don't go through Set.
		/// </summary>
		/// <param name="memberName"></param>
		protected void RaisePropertyChanged([CallerMemberName] string memberName = null)
			=> PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));

		/// <summary>
		/// Called after PropertyChanged has been raised because the stored value of <paramref name="memberName"/> changed.
		/// </summary>
		private protected virtual void OnValueChanged(string memberName) { }

		/// <summary>
		/// The names of the members that currently have a stored value.
		/// </summary>
		private protected IEnumerable<string> ValueNames => _currentValues.Keys;

		private void NotifyChanged(string memberName)
		{
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));
			OnValueChanged(memberName);
		}

		/// <summary>
		/// Defines the value of a member named <paramref name="memberName"/> with an <paramref name="expression"/>. The expression is used to calculate the value and any property references are extracted
		/// so changes to those properties will cause a recalculation and property change for <paramref name="memberName"/>.
		/// </summary>
		/// <param name="memberName"></param>
		/// <param name="expression"></param>
		/// <returns></returns>
		protected void Define<T>(string memberName, Expression<Func<T>> expression)
			=> DefineCore(memberName, expression, null);

		/// <summary>
		/// Version of Define that takes the member as an expression, such as () => FullName, so the compiler checks that <paramref name="expression"/> returns the member's type.
		/// </summary>
		protected void Define<T>(Expression<Func<T>> property, Expression<Func<T>> expression)
			=> DefineCore(GetMemberName(property), expression, null);

		/// <summary>
		/// Defines a calculated member that can also be assigned to. Setting the member (its setter should call Set as usual) passes the new value to <paramref name="writeBack"/>,
		/// which is expected to update the properties that <paramref name="expression"/> reads. The member is then recalculated once, so it always holds what <paramref name="expression"/> returns.
		/// </summary>
		/// <param name="memberName"></param>
		/// <param name="expression"></param>
		/// <param name="writeBack"></param>
		protected void Define<T>(string memberName, Expression<Func<T>> expression, Action<T> writeBack)
		{
			if (writeBack == null)
				throw new ArgumentNullException(nameof(writeBack));
			DefineCore(memberName, expression, writeBack);
		}

		/// <summary>
		/// Version of the writable Define that takes the member as an expression, such as () => FullName.
		/// </summary>
		protected void Define<T>(Expression<Func<T>> property, Expression<Func<T>> expression, Action<T> writeBack)
			=> Define(GetMemberName(property), expression, writeBack);

		private static string GetMemberName<T>(Expression<Func<T>> property)
		{
			var member = property.Body as MemberExpression;
			if (member == null)
				throw new ArgumentException("Expected a property access such as () => FullName.", nameof(property));
			return member.Member.Name;
		}

		/// <summary>
		/// Defines the value of a member named <paramref name="memberName"/> with a <paramref name="function"/>, which unlike a Define expression can have any number of statements.
		/// What it depends on is found by running it: every property read through Get while it runs is recorded, and a change to any of them runs it again.
		/// Properties that don't use Get aren't seen. To depend on one, give it a Define of its own and read that.
		/// </summary>
		/// <param name="memberName"></param>
		/// <param name="function"></param>
		protected void Compute<T>(string memberName, Func<T> function)
			=> ComputeCore(memberName, function, null);

		/// <summary>
		/// Version of Compute that takes the member as an expression, such as () => Status, so the compiler checks that <paramref name="function"/> returns the member's type.
		/// </summary>
		protected void Compute<T>(Expression<Func<T>> property, Func<T> function)
			=> ComputeCore(GetMemberName(property), function, null);

		/// <summary>
		/// Version of Compute for a member that can also be assigned to. See the writable Define.
		/// </summary>
		protected void Compute<T>(string memberName, Func<T> function, Action<T> writeBack)
		{
			if (writeBack == null)
				throw new ArgumentNullException(nameof(writeBack));
			ComputeCore(memberName, function, writeBack);
		}

		/// <summary>
		/// Version of the writable Compute that takes the member as an expression, such as () => Status.
		/// </summary>
		protected void Compute<T>(Expression<Func<T>> property, Func<T> function, Action<T> writeBack)
			=> Compute(GetMemberName(property), function, writeBack);

		/// <summary>
		/// Runs <paramref name="action"/> whenever the value of <paramref name="expression"/> changes, passing it the new value. The expression is tracked the way a Define expression is.
		/// Use it for things that should happen as a result of a change, such as loading the orders of the customer that was just selected.
		/// </summary>
		/// <param name="expression"></param>
		/// <param name="action"></param>
		/// <param name="runNow">True to also run <paramref name="action"/> straight away with the current value.</param>
		/// <returns>Dispose this to stop. Disposing the view model stops it too.</returns>
		protected IDisposable When<T>(Expression<Func<T>> expression, Action<T> action, bool runNow = false)
		{
			if (expression == null)
				throw new ArgumentNullException(nameof(expression));
			if (action == null)
				throw new ArgumentNullException(nameof(action));

			object[] roots;
			var template = expression.GetTemplate(out roots);
			var reaction = new Reaction<T>(this, template, roots, action, runNow);
			Start(reaction);
			return new ReactionHandle(this, reaction);
		}

		/// <summary>
		/// Holds back the recalculation of Define and Compute members, and When actions, on this thread until the returned object is disposed. Each one affected then runs once.
		/// Use it around a batch of changes, such as updating every item in a collection, that would otherwise recalculate the same total over and over.
		/// Until then calculated members keep the value they had. PropertyChanged for the properties being set is still raised as each one is set.
		/// </summary>
		/// <returns>Dispose this, on the same thread, to run what was held back.</returns>
		public static IDisposable DeferRecalculation()
		{
			if (_deferred == null)
				_deferred = new List<Definition>();
			_deferDepth++;
			return new Deferral();
		}

		private sealed class Deferral : IDisposable
		{
			public void Dispose()
			{
				if (_disposed)
					return;
				if (Environment.CurrentManagedThreadId != _threadId)
					throw new InvalidOperationException("DeferRecalculation has to be disposed on the thread it was called on.");
				_disposed = true;

				// deferrals can be nested. The outermost one does the work.
				if (--_deferDepth > 0)
					return;

				// a recalculation can cause others. They aren't held back any more, but go round again in case something was added.
				while (_deferred.Count > 0)
				{
					var pending = _deferred.ToArray();
					_deferred.Clear();
					foreach (var definition in pending)
						definition.IsPending = false;
					foreach (var definition in pending)
						definition.RecalculateNow();
				}
			}

			private readonly int _threadId = Environment.CurrentManagedThreadId;
			private bool _disposed;
		}

		[ThreadStatic]
		private static int _deferDepth;
		[ThreadStatic]
		private static List<Definition> _deferred;

		private sealed class ReactionHandle : IDisposable
		{
			public ReactionHandle(BaseViewModel owner, Definition reaction)
			{
				_owner = owner;
				_reaction = reaction;
			}

			public void Dispose()
			{
				_reaction.IsStopped = true;
				_reaction.Unsubscribe();
				_owner._disposeActions.Remove(_reaction.Unsubscribe);
			}

			private readonly BaseViewModel _owner;
			private readonly Definition _reaction;
		}

		private void DefineCore<T>(string memberName, Expression<Func<T>> expression, Action<T> writeBack)
		{
			object[] roots;
			var template = expression.GetTemplate(out roots);
			Start(new ExpressionDefinition<T>(this, memberName, template, roots, writeBack));
		}

		private void ComputeCore<T>(string memberName, Func<T> function, Action<T> writeBack)
		{
			if (function == null)
				throw new ArgumentNullException(nameof(function));
			Start(new FunctionDefinition<T>(this, memberName, function, writeBack));
		}

		private void Start<T>(Definition<T> definition)
		{
			_disposeActions.Add(definition.Unsubscribe);
			if (definition.IsWritable)
				_writers[definition.MemberName] = definition.Write;

			// set initial value, even when no dependencies were found.
			definition.RecalculateNow();
		}

		/// <summary>
		/// The Compute function that's running on this thread, if there is one. Get reports what it reads to it.
		/// </summary>
		[ThreadStatic]
		private static Definition _recorder;

		/// <summary>
		/// One Define or Compute call on one view model: recalculates the member and keeps track of what the calculation currently depends on.
		/// </summary>
		private abstract class Definition : IPropertyChangedTarget
		{
			protected Definition(BaseViewModel owner, string memberName)
			{
				Owner = owner;
				MemberName = memberName;
				_itemHandler = new WeakPropertyChangedListener(this, null).Handler;
			}

			public readonly string MemberName;
			protected readonly BaseViewModel Owner;

			/// <summary>True while it's waiting for a DeferRecalculation to end.</summary>
			public bool IsPending;
			/// <summary>True once it has been told to stop for good.</summary>
			public bool IsStopped;

			/// <summary>Recalculates, unless recalculation is being held back, in which case it happens when that ends.</summary>
			public abstract void Recalculate();
			public abstract void RecalculateNow();

			// a property of a collection item changed.
			void IPropertyChangedTarget.OnPropertyChanged(object sender, PropertyChangedEventArgs e) => Recalculate();

			/// <summary>
			/// True when the properties read from collection items are tracked one by one, so there's no need to listen to everything about every item.
			/// </summary>
			protected virtual bool TracksItemReads => false;

			// What a calculation depends on can change from one run to the next (a child or collection gets replaced, a different branch is taken)
			// so the dependencies are gone through every time: BeginUpdate, a Track for each one, EndUpdate. Only what's new gets subscribed to
			// and only what's no longer used gets unsubscribed from.

			protected void BeginUpdate()
			{
				_generation++;
				_liveObjects = 0;
				_liveCollections = 0;
			}

			protected void EndUpdate()
			{
				if (_liveObjects != _objects.Count)
				{
					foreach (var pair in _objects)
						if (pair.Value.Generation != _generation)
							_stale.Add(pair.Key);
					foreach (var key in _stale)
					{
						_objects[key].Unsubscribe();
						_objects.Remove(key);
					}
					_stale.Clear();
				}

				if (_liveCollections != _collections.Count)
				{
					foreach (var pair in _collections)
						if (pair.Value.Generation != _generation)
							_stale.Add(pair.Key);
					foreach (var key in _stale)
					{
						_collections[key].Unsubscribe();
						_collections.Remove(key);
					}
					_stale.Clear();
				}
			}

			public void Track(INotifyPropertyChanged notifier, string name)
			{
				ObjectSubscription subscription;
				if (!_objects.TryGetValue(notifier, out subscription))
				{
					subscription = new ObjectSubscription(this, notifier);
					_objects.Add(notifier, subscription);
				}
				if (subscription.Generation != _generation)
				{
					subscription.Generation = _generation;
					subscription.ClearNames();
					_liveObjects++;
				}
				subscription.AddName(name);
			}

			public void Track(INotifyCollectionChanged collection)
			{
				CollectionSubscription subscription;
				if (!_collections.TryGetValue(collection, out subscription))
				{
					subscription = new CollectionSubscription(this, collection);
					_collections.Add(collection, subscription);
				}
				if (subscription.Generation != _generation)
				{
					subscription.Generation = _generation;
					_liveCollections++;
				}
			}

			public void Unsubscribe()
			{
				foreach (var subscription in _objects.Values)
					subscription.Unsubscribe();
				_objects.Clear();
				foreach (var subscription in _collections.Values)
					subscription.Unsubscribe();
				_collections.Clear();
			}

			/// <summary>
			/// One handler on one object, however many of its properties are used.
			/// </summary>
			private sealed class ObjectSubscription : IPropertyChangedTarget
			{
				public ObjectSubscription(Definition definition, INotifyPropertyChanged notifier)
				{
					_definition = definition;
					_notifier = notifier;
					_handler = new WeakPropertyChangedListener(this, notifier).Handler;
					_notifier.PropertyChanged += _handler;
				}

				public int Generation;

				// usually one or two names, so a set is only made when there are more.
				public void AddName(string name)
				{
					if (_count == 0)
					{
						_first = name;
						_count = 1;
					}
					else if (HasName(name))
						return;
					else if (_count == 1)
					{
						_second = name;
						_count = 2;
					}
					else
					{
						if (_more == null)
							_more = new HashSet<string>();
						_more.Add(name);
						_count++;
					}
				}

				public void ClearNames()
				{
					_count = 0;
					_first = null;
					_second = null;
					_more?.Clear();
				}

				public void Unsubscribe() => _notifier.PropertyChanged -= _handler;

				private bool HasName(string name)
					=> _count > 0 && (name == _first || (_count > 1 && (name == _second || (_count > 2 && _more.Contains(name)))));

				void IPropertyChangedTarget.OnPropertyChanged(object sender, PropertyChangedEventArgs e)
				{
					// a null or empty name means every property changed.
					if (string.IsNullOrEmpty(e.PropertyName) || HasName(e.PropertyName))
						_definition.Recalculate();
				}

				private readonly Definition _definition;
				private readonly INotifyPropertyChanged _notifier;
				private readonly PropertyChangedEventHandler _handler;
				private int _count;
				private string _first;
				private string _second;
				private HashSet<string> _more;
			}

			/// <summary>
			/// A collection and its items. Adding, removing or replacing items triggers recalculation, and so does a change to any property of an item.
			/// Which item properties an expression reads isn't known, so this can recalculate more often than needed, but Set only notifies when the value really changed.
			/// </summary>
			private sealed class CollectionSubscription : ICollectionChangedTarget
			{
				public CollectionSubscription(Definition definition, INotifyCollectionChanged collection)
				{
					_definition = definition;
					_collection = collection;
					_handler = new WeakCollectionChangedListener(this, collection).Handler;
					_collection.CollectionChanged += _handler;
					AddAllItems();
				}

				public int Generation;

				public void Unsubscribe()
				{
					_collection.CollectionChanged -= _handler;
					RemoveAllItems();
				}

				void ICollectionChangedTarget.OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
				{
					// keep up with the items from what the event says changed, so a big collection isn't gone through again on every change.
					switch (e.Action)
					{
						case NotifyCollectionChangedAction.Add when e.NewItems != null:
							AddItems(e.NewItems);
							break;
						case NotifyCollectionChangedAction.Remove when e.OldItems != null:
							RemoveItems(e.OldItems);
							break;
						case NotifyCollectionChangedAction.Replace when e.NewItems != null && e.OldItems != null:
							RemoveItems(e.OldItems);
							AddItems(e.NewItems);
							break;
						case NotifyCollectionChangedAction.Move:
							break;
						default:
							// a reset, or an event that doesn't say which items it's about.
							RemoveAllItems();
							AddAllItems();
							break;
					}
					_definition.Recalculate();
				}

				private void AddAllItems()
				{
					var items = _collection as IEnumerable;
					if (items != null)
						AddItems(items);
				}

				private void AddItems(IEnumerable items)
				{
					foreach (var element in items)
					{
						var item = element as INotifyPropertyChanged;
						if (item == null)
							continue;

						// a Compute function's reads of a view model's properties are tracked exactly. Other kinds of item still have to be listened to as a whole.
						if (_definition.TracksItemReads && item is BaseViewModel)
							continue;

						// the same item can be in a collection more than once.
						int count;
						if (_items.TryGetValue(item, out count))
							_items[item] = count + 1;
						else
						{
							_items.Add(item, 1);
							item.PropertyChanged += _definition._itemHandler;
						}
					}
				}

				private void RemoveItems(IEnumerable items)
				{
					foreach (var element in items)
					{
						int count;
						if (element == null || !_items.TryGetValue(element, out count))
							continue;

						if (count > 1)
							_items[element] = count - 1;
						else
						{
							_items.Remove(element);
							((INotifyPropertyChanged)element).PropertyChanged -= _definition._itemHandler;
						}
					}
				}

				private void RemoveAllItems()
				{
					foreach (var item in _items.Keys)
						((INotifyPropertyChanged)item).PropertyChanged -= _definition._itemHandler;
					_items.Clear();
				}

				private readonly Definition _definition;
				private readonly INotifyCollectionChanged _collection;
				private readonly NotifyCollectionChangedEventHandler _handler;
				private readonly Dictionary<object, int> _items = new Dictionary<object, int>(ReferenceComparer.Instance);
			}

			private readonly PropertyChangedEventHandler _itemHandler;
			private readonly Dictionary<object, ObjectSubscription> _objects = new Dictionary<object, ObjectSubscription>(ReferenceComparer.Instance);
			private readonly Dictionary<object, CollectionSubscription> _collections = new Dictionary<object, CollectionSubscription>(ReferenceComparer.Instance);
			private readonly List<object> _stale = new List<object>();
			private int _generation;
			private int _liveObjects;
			private int _liveCollections;
		}

		private abstract class Definition<T> : Definition
		{
			protected Definition(BaseViewModel owner, string memberName, Action<T> writeBack)
				: base(owner, memberName)
			{
				_writeBack = writeBack;
			}

			public bool IsWritable => _writeBack != null;

			/// <summary>The definition to report Get calls to while calculating, if that's how it finds its dependencies.</summary>
			protected virtual Definition Recorder => null;

			/// <summary>Calculates the value and updates the subscriptions to match what the calculation depended on.</summary>
			protected abstract T CalculateAndTrack();

			/// <summary>Calculates the value and nothing else.</summary>
			protected abstract T Calculate();

			public sealed override void Recalculate()
			{
				// a change made on another thread is brought over to the thread the view model belongs to.
				if (Owner._context != null && Environment.CurrentManagedThreadId != Owner._threadId)
					Owner._context.Send(state => ((Definition<T>)state).RecalculateOnOwnThread(), this);
				else
					RecalculateOnOwnThread();
			}

			private void RecalculateOnOwnThread()
			{
				if (_deferDepth > 0)
				{
					if (!IsPending)
					{
						IsPending = true;
						_deferred.Add(this);
					}
					return;
				}
				RecalculateNow();
			}

			public sealed override void RecalculateNow()
			{
				// while a value is being written back the sources are only part way updated. Write recalculates once it's done.
				if (Owner.disposedValue || IsStopped || _writing || _calculating)
					return;

				T value;
				var outerRecorder = _recorder;
				_recorder = Recorder;
				_calculating = true;
				try
				{
					value = CalculateAndTrack();
				}
				finally
				{
					_calculating = false;
					_recorder = outerRecorder;
				}

				Apply(value);
			}

			/// <summary>What to do with a newly calculated value. Normally it becomes the value of the member.</summary>
			protected virtual void Apply(T value) => Owner.SetCore(value, MemberName);

			/// <summary>
			/// Called in place of Set when the member is assigned to.
			/// </summary>
			public void Write(object written)
			{
				if (_writing)
				{
					// the write back function assigned to its own member. The recalculation that follows decides the value.
					return;
				}

				object before;
				Owner._currentValues.TryGetValue(MemberName, out before);

				_writing = true;
				try
				{
					_writeBack((T)written);
				}
				finally
				{
					_writing = false;
				}

				// nothing is listening to the sources after Dispose, but an assignment should still take effect.
				if (Owner.disposedValue)
					Owner.SetCore(Calculate(), MemberName);
				else
					RecalculateNow();

				// the write was refused or adjusted back to the old value, so no change was raised. Whoever assigned the
				// value (a text box, say) is still showing what was written and needs telling to read the member again.
				object after;
				Owner._currentValues.TryGetValue(MemberName, out after);
				if (Equals(before, after) && !Equals(after, written))
					Owner.NotifyChanged(MemberName);
			}

			private readonly Action<T> _writeBack;
			private bool _writing;
			private bool _calculating;
		}

		/// <summary>
		/// A Define: the dependencies are the member paths found in the expression.
		/// </summary>
		private class ExpressionDefinition<T> : Definition<T>
		{
			public ExpressionDefinition(BaseViewModel owner, string memberName, DefinitionTemplate<T> template, object[] roots, Action<T> writeBack)
				: base(owner, memberName, writeBack)
			{
				_calculate = template.Calculate;
				_paths = template.Paths;
				_roots = roots;
			}

			protected override T Calculate() => _calculate(_roots);

			protected override T CalculateAndTrack()
			{
				var value = _calculate(_roots);

				BeginUpdate();
				foreach (var path in _paths)
				{
					// follow the path from its root, reading the current value of each member.
					var current = path.RootIndex < 0 ? null : _roots[path.RootIndex];
					var steps = path.Steps;
					for (var i = 0; i < steps.Length; i++)
					{
						var step = steps[i];
						if (current == null && !step.IsStatic)
							break;

						// fields can't notify, properties of an INotifyPropertyChanged can.
						if (step.Notifies)
						{
							var notifier = current as INotifyPropertyChanged;
							if (notifier != null)
								Track(notifier, step.Name);
						}

						if (i == steps.Length - 1 && !path.ReadLast)
							break;

						current = step.Read(current);
						var collection = current as INotifyCollectionChanged;
						if (collection != null)
							Track(collection);
					}
				}
				EndUpdate();

				return value;
			}

			private readonly Func<object[], T> _calculate;
			private readonly MemberPath[] _paths;
			private readonly object[] _roots;
		}

		/// <summary>
		/// A When: calculated and tracked like a Define, but the value is handed to an action when it changes and isn't stored as a member.
		/// </summary>
		private sealed class Reaction<T> : ExpressionDefinition<T>
		{
			public Reaction(BaseViewModel owner, DefinitionTemplate<T> template, object[] roots, Action<T> action, bool runNow)
				: base(owner, null, template, roots, null)
			{
				_action = action;
				_runFirst = runNow;
			}

			protected override void Apply(T value)
			{
				var changed = _hasValue ? !EqualityComparer<T>.Default.Equals(value, _value) : _runFirst;
				_hasValue = true;
				_value = value;
				if (!changed)
					return;

				// what the action reads isn't part of any Compute function that happens to be running.
				var recorder = _recorder;
				_recorder = null;
				try
				{
					_action(value);
				}
				finally
				{
					_recorder = recorder;
				}
			}

			private readonly Action<T> _action;
			private readonly bool _runFirst;
			private bool _hasValue;
			private T _value;
		}

		// The objects a view model depends on hold on to its event handlers. If those handlers held on to the view model, a view model that
		// depends on something long lived (a settings object shared by the whole application, say) would stay in memory for as long as that
		// does unless it was disposed. So the handlers given out belong to a small listener that only holds its target weakly, and takes
		// itself off the event once the target has been collected.

		private interface IPropertyChangedTarget
		{
			void OnPropertyChanged(object sender, PropertyChangedEventArgs e);
		}

		private interface ICollectionChangedTarget
		{
			void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e);
		}

		private sealed class WeakPropertyChangedListener
		{
			/// <param name="target"></param>
			/// <param name="source">The object whose event this is for, or null when it's for more than one. Then the sender of the event is used to unsubscribe.</param>
			public WeakPropertyChangedListener(IPropertyChangedTarget target, INotifyPropertyChanged source)
			{
				_target = new WeakReference<IPropertyChangedTarget>(target);
				_source = source;
				Handler = OnPropertyChanged;
			}

			public readonly PropertyChangedEventHandler Handler;

			private void OnPropertyChanged(object sender, PropertyChangedEventArgs e)
			{
				IPropertyChangedTarget target;
				if (_target.TryGetTarget(out target))
					target.OnPropertyChanged(sender, e);
				else
				{
					var source = _source ?? sender as INotifyPropertyChanged;
					if (source != null)
						source.PropertyChanged -= Handler;
				}
			}

			private readonly WeakReference<IPropertyChangedTarget> _target;
			private readonly INotifyPropertyChanged _source;
		}

		private sealed class WeakCollectionChangedListener
		{
			public WeakCollectionChangedListener(ICollectionChangedTarget target, INotifyCollectionChanged source)
			{
				_target = new WeakReference<ICollectionChangedTarget>(target);
				_source = source;
				Handler = OnCollectionChanged;
			}

			public readonly NotifyCollectionChangedEventHandler Handler;

			private void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
			{
				ICollectionChangedTarget target;
				if (_target.TryGetTarget(out target))
					target.OnCollectionChanged(sender, e);
				else
					_source.CollectionChanged -= Handler;
			}

			private readonly WeakReference<ICollectionChangedTarget> _target;
			private readonly INotifyCollectionChanged _source;
		}

		/// <summary>
		/// A Compute: the dependencies are whatever Get reports being read while the function runs.
		/// </summary>
		private sealed class FunctionDefinition<T> : Definition<T>
		{
			public FunctionDefinition(BaseViewModel owner, string memberName, Func<T> function, Action<T> writeBack)
				: base(owner, memberName, writeBack)
			{
				_function = function;
			}

			protected override Definition Recorder => this;
			protected override bool TracksItemReads => true;

			protected override T Calculate() => _function();

			protected override T CalculateAndTrack()
			{
				BeginUpdate();
				try
				{
					return _function();
				}
				finally
				{
					// if the function threw, what it read before that is still tracked so a change there gives it another go.
					EndUpdate();
				}
			}

			private readonly Func<T> _function;
		}

		private sealed class ReferenceComparer : IEqualityComparer<object>
		{
			public static readonly ReferenceComparer Instance = new ReferenceComparer();
			bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
			int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
		}

		/// <summary>
		/// Any change to <paramref name="memberName"/> will be validated with <paramref name="validationFunc"/>. <paramref name="validationFunc"/> should return a return an error message (string), 
		/// a custom error object, or null if the property is in a valid state.
		/// </summary>
		/// <param name="memberName"></param>
		/// <param name="validationFunc"></param>
		protected void Validate(string memberName, Func<object> validationFunc)
			=> AddValidationRule(memberName, validationFunc);

		/// <summary>
		/// Validates the whole object on any change to any of the properties using the validation function: <paramref name="validationFunc"/>. <paramref name="validationFunc"/> should return a return an error message (string), 
		/// a custom error object, or null if the object is in a valid state.
		/// </summary>
		/// <param name="validationFunc"></param>
		protected void ValidateWhole(Func<object> validationFunc)
			=> AddValidationRule(string.Empty, validationFunc);

		private void RunValidation(string memberName)
        {
			// nothing to run and nothing to clear.
			if (_validationRules.Count == 0 && _errors.Count == 0)
				return;

			var hadErrors = _errors.Remove(memberName);
			List<Func<object>> rules;
			if(_validationRules.TryGetValue(memberName, out rules))
            {
				var errors = rules.Select(rule => rule()).Where(error => error != null).ToList();
				if (errors.Any())
					_errors[memberName] = errors;
            }
			if (hadErrors || _errors.ContainsKey(memberName))
				ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(memberName));
        }
		private void AddValidationRule(string memberName, Func<object> rule)
		{
			List<Func<object>> rules = null;
			if(!_validationRules.TryGetValue(memberName, out rules))
            {
				rules = new List<Func<object>>();
				_validationRules[memberName] = rules;
            }
			rules.Add(rule);

			// validate the initial state rather than waiting for the first Set.
			RunValidation(memberName);
		}


		#region INotifyDataErrorInfo
		/// <summary>True when any property, or the object as a whole, has validation errors.</summary>
		public bool HasErrors => _errors.Any();
		/// <summary>
		/// Gets the validation errors of <paramref name="propertyName"/>, or of the object as a whole when it's null or empty.
		/// </summary>
		public IEnumerable GetErrors(string propertyName)
		{
			List<object> errors;
			// null and empty both mean the whole object errors.
			if (_errors.TryGetValue(propertyName ?? string.Empty, out errors))
				return errors;
			return new object[] { };
		}
		#endregion
		private Dictionary<string, List<Func<object>>> _validationRules = new Dictionary<string, List<Func<object>>>();
		private Dictionary<string, List<object>> _errors = new Dictionary<string, List<object>>();
		private Dictionary<string, object> _currentValues = new Dictionary<string, object>();
		private Dictionary<string, Action<object>> _writers = new Dictionary<string, Action<object>>();
		// the thread the view model was created on and the way back to it, when that thread has one (a user interface thread does).
		private readonly SynchronizationContext _context = SynchronizationContext.Current;
		private readonly int _threadId = Environment.CurrentManagedThreadId;
		#region IDisposable
		private List<Action> _disposeActions = new List<Action>();
		private bool disposedValue;

		/// <summary>
		/// Stops every Define, Compute and When, and unsubscribes from everything they were tracking.
		/// </summary>
		protected virtual void Dispose(bool disposing)
		{
			if (!disposedValue)
			{
				if (disposing)
				{
					// TODO: dispose managed state (managed objects)
					foreach(var action in _disposeActions)
						action();
					_disposeActions.Clear();					
				}
				disposedValue = true;
			}
		}
	
		/// <summary>
		/// Stops every Define, Compute and When, and unsubscribes from everything they were tracking.
		/// </summary>
		public void Dispose()
		{
			// Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
			Dispose(disposing: true);
			GC.SuppressFinalize(this);
		}

        #endregion
    }
}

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
using System.Collections.Concurrent;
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
using System.Threading.Tasks;
using FunctionalMVVM.Extensions;

namespace FunctionalMVVM
{
	/// <summary>
	/// Base class for view models. Properties keep their values with Get and Set, which raises PropertyChanged, and can be calculated from other properties with Define and Compute.
	/// </summary>
	public abstract class BaseViewModel : INotifyPropertyChanged, INotifyDataErrorInfo, IDisposable
	{
		/// <summary>Raised when the value of a property changes.</summary>
		public event PropertyChangedEventHandler PropertyChanged
		{
			add
			{
				// Define and Compute members wait to be read before they're calculated, but someone listening expects to be told when any of them
				// changes, read or not. So they're all calculated now, before the handler goes on: it never saw them get their first values
				// when that happened in the constructor either. The library's own listeners don't count: they only care about the members they've read.
				var wake = value != null && !(value.Target is WeakPropertyChangedListener) && !(value.Target is IPropertyChangedTarget);
				try
				{
					if (wake)
					{
						_listenedTo = true;
						if (_dormant != null && _dormant.Count != 0)
							WakeAll();
					}
				}
				finally
				{
					PropertyChangedEventHandler seen, current = _propertyChanged;
					do
					{
						seen = current;
						current = Interlocked.CompareExchange(ref _propertyChanged, (PropertyChangedEventHandler)Delegate.Combine(seen, value), seen);
					}
					while (current != seen);
				}
			}
			remove
			{
				PropertyChangedEventHandler seen, current = _propertyChanged;
				do
				{
					seen = current;
					current = Interlocked.CompareExchange(ref _propertyChanged, (PropertyChangedEventHandler)Delegate.Remove(seen, value), seen);
				}
				while (current != seen);
			}
		}
		private PropertyChangedEventHandler _propertyChanged;
		// true once anything outside the library has listened to PropertyChanged. From then on members are calculated as soon as they're defined.
		private bool _listenedTo;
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
			if (!_currentValues.TryGetValue(memberName, out value))
			{
				// nothing stored. Either it has never been set, or it's a Define or Compute member that hasn't been needed until now.
				if (_dormant == null || _dormant.Count == 0 || !Wake(memberName) || !_currentValues.TryGetValue(memberName, out value))
					return defaultValue;
			}

			if (recorder != null)
			{
				var collection = value as INotifyCollectionChanged;
				if (collection != null)
					recorder.Track(collection);
			}
			if (value is T typed)
				return typed;
			return ConvertStored<T>(value, memberName);
		}

		private static T ConvertStored<T>(object value, string memberName)
		{
			if (value == null)
			{
				if (default(T) == null)
					return default;
			}
			else
			{
				try
				{
					// not a T as such, but something that unboxes to one: an int read as an enum, say.
					return (T)value;
				}
				catch (InvalidCastException)
				{
				}
			}

			// the usual cause is a getter like "public double Price => Get(0)": the 0 makes it Get<int>, which works until a double is stored.
			throw new InvalidCastException(
				$"'{memberName}' holds {(value == null ? "null" : "a " + value.GetType().Name)} but its getter asked Get for a {typeof(T).Name}. " +
				$"Give Get a default of the property's own type, such as Get(0.0) for a double, or name the type: Get<double>().");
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
		/// <returns>True when the value of the member changed, which is when PropertyChanged is raised for it. The first Set of a member is
		///compared with the default its getter had been returning.</returns>
		protected bool Set(object value, [CallerMemberName] string memberName = null)
		{
			// a Set made on another thread is brought over to the thread the view model belongs to.
			if (_context != null && Environment.CurrentManagedThreadId != _threadId)
				return SendSet(value, memberName);
			return SetOnOwnThread(value, memberName);
		}

		private bool SendSet(object value, string memberName)
		{
			var changed = false;
			_context.Send(state => changed = SetOnOwnThread(value, memberName), null);
			return changed;
		}

		private bool SetOnOwnThread(object value, string memberName)
		{
			// a Define or Compute member that's assigned to before it has been read.
			if (_dormant != null && _dormant.Count != 0)
				Wake(memberName);

			Func<object, bool> writer;
			if (_writers.TryGetValue(memberName, out writer))
				return writer(value);
			return SetCore(value, memberName);
		}

		private bool SetCore(object value, string memberName)
		{
			var recorder = _recorder;
			if (recorder == null)
				return StoreAndNotify(value, memberName);

			// a Compute function is running and has set something. What the validation rules and PropertyChanged handlers read isn't part of that function.
			_recorder = null;
			try
			{
				return StoreAndNotify(value, memberName);
			}
			finally
			{
				_recorder = recorder;
			}
		}

		private bool StoreAndNotify(object value, string memberName)
		{
			object currentValue;
			var hadValue = _currentValues.TryGetValue(memberName, out currentValue);
			// nothing stored yet: what the property has been returning is its getter's default, so that's what the new value is compared with.
			var comparable = hadValue || TryReadDefault(memberName, out currentValue);
			_currentValues[memberName] = value;

			// validate first so PropertyChanged handlers see up to date errors.
			RunValidation(memberName);
			RunValidation(string.Empty);

			// when there's no getter to ask (a name that isn't a property, as on a DynamicViewModel) a first Set counts as a change.
			if (comparable && Equals(value, currentValue))
				return false;
			NotifyChanged(memberName);
			return true;
		}

		/// <summary>
		/// Reads the property named <paramref name="memberName"/> through its getter. Used while nothing is stored for it, when that gives the getter's default.
		/// </summary>
		private bool TryReadDefault(string memberName, out object value)
		{
			value = null;
			if (_getters == null)
				_getters = _gettersByType.GetOrAdd(GetType(), type => new ConcurrentDictionary<string, Func<object, object>>());

			Func<object, object> getter;
			if (!_getters.TryGetValue(memberName, out getter))
			{
				getter = FindGetter(GetType(), memberName);
				_getters[memberName] = getter;
			}
			if (getter == null)
				return false;

			try
			{
				value = getter(this);
				return true;
			}
			catch (Exception)
			{
				// a getter that can't cope with there being no value yet. Not knowing the default is no reason for Set to fail.
				return false;
			}
		}

		private static Func<object, object> FindGetter(Type type, string memberName)
		{
			// class by class, so a property that hides one of a base class isn't ambiguous.
			for (; type != null && type != typeof(object); type = type.BaseType)
			{
				var property = type.GetProperty(memberName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
				if (property == null)
					continue;
				var getter = property.GetGetMethod(true);
				if (getter == null || property.GetIndexParameters().Length != 0)
					return null;
				return (Func<object, object>)_makeGetter.MakeGenericMethod(type, property.PropertyType).Invoke(null, new object[] { getter });
			}
			return null;
		}

		// a delegate straight to the getter: far quicker to call than going through reflection each time.
		private static Func<object, object> MakeGetter<TOwner, TValue>(MethodInfo getter)
		{
			var typed = (Func<TOwner, TValue>)getter.CreateDelegate(typeof(Func<TOwner, TValue>));
			return owner => typed((TOwner)owner);
		}

		private static readonly MethodInfo _makeGetter = typeof(BaseViewModel).GetMethod(nameof(MakeGetter), BindingFlags.Static | BindingFlags.NonPublic);
		private static readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, Func<object, object>>> _gettersByType = new ConcurrentDictionary<Type, ConcurrentDictionary<string, Func<object, object>>>();
		// the getters of this view model's type, by property name. Shared by every instance of the type.
		private ConcurrentDictionary<string, Func<object, object>> _getters;

		/// <summary>
		/// Invokes the PropertyChanged event for <paramref name="memberName"/>. Set does this already; it's here for members that don't go through Set.
		/// </summary>
		/// <param name="memberName"></param>
		protected void RaisePropertyChanged([CallerMemberName] string memberName = null)
			=> _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));

		/// <summary>
		/// Called after PropertyChanged has been raised because the value of <paramref name="memberName"/> changed, whether it was Set or recalculated by a Define or Compute.
		/// Override it to act on changes without subscribing to the view model's own event. It isn't called for RaisePropertyChanged.
		/// </summary>
		/// <param name="memberName"></param>
		protected virtual void OnValueChanged(string memberName) { }

		/// <summary>
		/// Recalculates the Define or Compute member named <paramref name="memberName"/>. It's for a calculation that reads something which can't be tracked,
		/// such as a field or a property of an object that doesn't raise PropertyChanged: call it when that changes.
		/// </summary>
		/// <param name="memberName"></param>
		protected void Recalculate(string memberName)
		{
			if (memberName == null)
				throw new ArgumentNullException(nameof(memberName));

			var found = false;
			for (var i = 0; i < _definitions.Count; i++)
			{
				var definition = _definitions[i];
				if (definition.MemberName != memberName)
					continue;
				found = true;

				// one that hasn't been calculated yet will read the latest values when it is.
				if (!IsDormant(definition))
					definition.Recalculate();
			}
			if (!found)
				throw new ArgumentException($"'{memberName}' has no Define or Compute to recalculate.", nameof(memberName));
		}

		/// <summary>
		/// Version of Recalculate that takes the member as an expression, such as () => Border.
		/// </summary>
		protected void Recalculate<T>(Expression<Func<T>> property)
			=> Recalculate(GetMemberName(property));

		/// <summary>
		/// The names of the members that currently have a stored value.
		/// </summary>
		private protected IEnumerable<string> ValueNames
		{
			get
			{
				if (_dormant != null && _dormant.Count != 0)
					WakeAll();
				return _currentValues.Keys;
			}
		}

		// A Define or Compute member isn't calculated, and doesn't listen to anything, until its value is needed: when it's first read or assigned to,
		// or when something starts listening to PropertyChanged. A list of a thousand rows with ten calculated texts each only pays for the rows that get shown.

		private bool IsDormant(Definition definition)
		{
			Definition dormant;
			return _dormant != null && definition.MemberName != null && _dormant.TryGetValue(definition.MemberName, out dormant) && dormant == definition;
		}

		private bool Wake(string memberName)
		{
			Definition definition;
			if (!_dormant.TryGetValue(memberName, out definition))
				return false;

			// taken out first, so a calculation that reads its own member gets the default rather than going round again.
			_dormant.Remove(memberName);
			definition.Wake();
			return true;
		}

		private void WakeAll()
		{
			if (_context != null && Environment.CurrentManagedThreadId != _threadId)
			{
				_context.Send(state => ((BaseViewModel)state).WakeAll(), this);
				return;
			}

			// in the order they were defined. Waking one can wake others that it reads.
			var all = new Definition[_dormant.Count];
			_dormant.Values.CopyTo(all, 0);
			foreach (var definition in all)
				if (IsDormant(definition))
					Wake(definition.MemberName);
		}

		/// <summary>
		/// Gets the command of the property named <paramref name="memberName"/>, making it from <paramref name="execute"/> the first time. Every read after that returns the same command,
		/// so a command can be declared in one line: <c>public ActionCommand Save => Command(DoSave);</c>
		/// </summary>
		/// <param name="execute">What the command does.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment. Leave it out for a command that always can.</param>
		/// <param name="memberName"></param>
		protected ActionCommand Command(Action execute, Func<bool> canExecute = null, [CallerMemberName] string memberName = null)
		{
			object command;
			if (_commands == null)
				_commands = new Dictionary<string, object>();
			if (!_commands.TryGetValue(memberName, out command))
			{
				command = new ActionCommand(execute, canExecute);
				_commands[memberName] = command;
			}
			return (ActionCommand)command;
		}

		/// <summary>
		/// Version of the Command method for a method that takes the command's parameter. The type has to be given, since C# can't work it out from a method name:
		/// <c>public ActionCommand&lt;int&gt; Remove => Command&lt;int&gt;(RemoveAt);</c>
		/// </summary>
		/// <param name="execute">What the command does with its parameter.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment with a given parameter. Leave it out for a command that always can.</param>
		/// <param name="memberName"></param>
		protected ActionCommand<T> Command<T>(Action<T> execute, Func<T, bool> canExecute = null, [CallerMemberName] string memberName = null)
		{
			object command;
			if (_commands == null)
				_commands = new Dictionary<string, object>();
			if (!_commands.TryGetValue(memberName, out command))
			{
				command = new ActionCommand<T>(execute, canExecute);
				_commands[memberName] = command;
			}
			return (ActionCommand<T>)command;
		}

		/// <summary>
		/// Version of the Command method for an async method: <c>public AsyncCommand Save => Command(SaveAsync);</c>
		/// The command can't be used while a run of it is still going.
		/// </summary>
		/// <param name="execute">What the command does.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment. Leave it out for a command that always can.</param>
		/// <param name="allowConcurrent">True for a command that stays usable while a run of it is still going, a Stop button for instance.</param>
		/// <param name="memberName"></param>
		protected AsyncCommand Command(Func<Task> execute, Func<bool> canExecute = null, bool allowConcurrent = false, [CallerMemberName] string memberName = null)
		{
			object command;
			if (_commands == null)
				_commands = new Dictionary<string, object>();
			if (!_commands.TryGetValue(memberName, out command))
			{
				command = new AsyncCommand(execute, canExecute, allowConcurrent);
				_commands[memberName] = command;
			}
			return (AsyncCommand)command;
		}

		/// <summary>
		/// Version of the Command method for an async method that takes the command's parameter:
		/// <c>public AsyncCommand&lt;string&gt; Open => Command&lt;string&gt;(OpenAsync);</c>
		/// </summary>
		/// <param name="execute">What the command does with its parameter.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment with a given parameter. Leave it out for a command that always can.</param>
		/// <param name="allowConcurrent">True for a command that stays usable while a run of it is still going.</param>
		/// <param name="memberName"></param>
		protected AsyncCommand<T> Command<T>(Func<T, Task> execute, Func<T, bool> canExecute = null, bool allowConcurrent = false, [CallerMemberName] string memberName = null)
		{
			object command;
			if (_commands == null)
				_commands = new Dictionary<string, object>();
			if (!_commands.TryGetValue(memberName, out command))
			{
				command = new AsyncCommand<T>(execute, canExecute, allowConcurrent);
				_commands[memberName] = command;
			}
			return (AsyncCommand<T>)command;
		}

		private void NotifyChanged(string memberName)
		{
			_propertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));
			if (_watchers != null)
			{
				Action watchers;
				if (_watchers.TryGetValue(memberName, out watchers))
					watchers();
			}
			OnValueChanged(memberName);
		}

		// an assignment to a writable member was refused: the value is the same, but whoever assigned it needs to read it again.
		private void NotifyRefused(string memberName)
		{
			_propertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));
			OnValueChanged(memberName);
		}

		/// <summary>
		/// Runs <paramref name="action"/> whenever the value of this view model's property named <paramref name="memberName"/> changes, whether it was Set or recalculated.
		/// It does what the When that takes an expression does for a single property, without the cost of an expression: nothing is built or tracked, the action is simply called when
		/// that property changes. Unlike that When it isn't held back by DeferRecalculation.
		/// </summary>
		/// <param name="memberName"></param>
		/// <param name="action"></param>
		/// <param name="runNow">True to also run <paramref name="action"/> straight away.</param>
		/// <returns>Dispose this to stop. Disposing the view model stops it too.</returns>
		protected IDisposable When(string memberName, Action action, bool runNow = false)
		{
			if (memberName == null)
				throw new ArgumentNullException(nameof(memberName));
			if (action == null)
				throw new ArgumentNullException(nameof(action));

			// a calculated member has to be calculated before it can be seen to change.
			if (_dormant != null && _dormant.Count != 0)
				Wake(memberName);

			if (_watchers == null)
				_watchers = new Dictionary<string, Action>();
			Action watchers;
			_watchers.TryGetValue(memberName, out watchers);
			_watchers[memberName] = watchers + action;

			if (runNow)
			{
				// what the action reads isn't part of any Compute function that happens to be running.
				var recorder = _recorder;
				_recorder = null;
				try
				{
					action();
				}
				finally
				{
					_recorder = recorder;
				}
			}
			return new Watch(this, memberName, action);
		}

		/// <summary>
		/// Version of the When that takes a property name which passes the new value to <paramref name="action"/>. The type has to match the property's:
		/// <c>When&lt;Customer&gt;(nameof(SelectedCustomer), customer => LoadOrders(customer));</c>
		/// </summary>
		protected IDisposable When<T>(string memberName, Action<T> action, bool runNow = false)
		{
			if (action == null)
				throw new ArgumentNullException(nameof(action));
			return When(memberName, () => action(ReadMember<T>(memberName)), runNow);
		}

		private T ReadMember<T>(string memberName)
		{
			object value;
			if (!_currentValues.TryGetValue(memberName, out value) && !TryReadDefault(memberName, out value))
				return default;
			if (value is T typed)
				return typed;
			return ConvertStored<T>(value, memberName);
		}

		private sealed class Watch : IDisposable
		{
			public Watch(BaseViewModel owner, string memberName, Action action)
			{
				_owner = owner;
				_memberName = memberName;
				_action = action;
			}

			public void Dispose()
			{
				Action watchers;
				if (_owner._watchers == null || !_owner._watchers.TryGetValue(_memberName, out watchers))
					return;
				watchers -= _action;
				if (watchers == null)
					_owner._watchers.Remove(_memberName);
				else
					_owner._watchers[_memberName] = watchers;
			}

			private readonly BaseViewModel _owner;
			private readonly string _memberName;
			private readonly Action _action;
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
				_owner._definitions.Remove(_reaction);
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
			_definitions.Add(definition);
			if (definition.IsWritable)
				_writers[definition.MemberName] = definition.Write;

			// a When has to be watching from the start, and so does a member that's being watched or belongs to a view model that's being listened to.
			if (definition.MemberName == null || _listenedTo || (_watchers != null && _watchers.ContainsKey(definition.MemberName)))
			{
				definition.Wake();
				return;
			}

			// otherwise the first calculation waits until the value is needed.
			if (_dormant == null)
				_dormant = new Dictionary<string, Definition>();
			else
				Wake(definition.MemberName);
			_dormant[definition.MemberName] = definition;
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
			/// <summary>Calculates for the first time.</summary>
			public abstract void Wake();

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
				if (_objects != null && _liveObjects != _objects.Count)
				{
					if (_stale == null)
						_stale = new List<object>();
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

				if (_collections != null && _liveCollections != _collections.Count)
				{
					if (_stale == null)
						_stale = new List<object>();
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
				if (_objects == null)
					_objects = new Dictionary<object, ObjectSubscription>(ReferenceComparer.Instance);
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
				if (_collections == null)
					_collections = new Dictionary<object, CollectionSubscription>(ReferenceComparer.Instance);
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
				if (_objects != null)
				{
					foreach (var subscription in _objects.Values)
						subscription.Unsubscribe();
					_objects.Clear();
				}
				if (_collections != null)
				{
					foreach (var subscription in _collections.Values)
						subscription.Unsubscribe();
					_collections.Clear();
				}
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

					// a weak listener is there so the notifier doesn't keep the view model alive. The view model's own properties are the usual
					// thing to depend on, and it can't outlive itself, so those are spared the cost of one.
					if (ReferenceEquals(notifier, definition.Owner))
						_handler = OnOwnerPropertyChanged;
					else
						_handler = new WeakPropertyChangedListener(this, notifier).Handler;
					_notifier.PropertyChanged += _handler;
				}

				private void OnOwnerPropertyChanged(object sender, PropertyChangedEventArgs e)
					=> ((IPropertyChangedTarget)this).OnPropertyChanged(sender, e);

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
							item.PropertyChanged += _definition.ItemHandler;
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
							((INotifyPropertyChanged)element).PropertyChanged -= _definition.ItemHandler;
						}
					}
				}

				private void RemoveAllItems()
				{
					foreach (var item in _items.Keys)
						((INotifyPropertyChanged)item).PropertyChanged -= _definition.ItemHandler;
					_items.Clear();
				}

				private readonly Definition _definition;
				private readonly INotifyCollectionChanged _collection;
				private readonly NotifyCollectionChangedEventHandler _handler;
				private readonly Dictionary<object, int> _items = new Dictionary<object, int>(ReferenceComparer.Instance);
			}

			// one handler shared by every collection item. Like the rest of these it's only made when it's needed: most definitions never use a collection.
			private PropertyChangedEventHandler ItemHandler => _itemHandler ?? (_itemHandler = new WeakPropertyChangedListener(this, null).Handler);
			private PropertyChangedEventHandler _itemHandler;
			private Dictionary<object, ObjectSubscription> _objects;
			private Dictionary<object, CollectionSubscription> _collections;
			private List<object> _stale;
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

			public sealed override void Wake()
			{
				if (!Owner.disposedValue)
					RecalculateNow();
				else if (MemberName != null && !IsStopped)
				{
					// nothing is listened to after Dispose, but a member read for the first time should still have its value.
					Owner.SetCore(Calculate(), MemberName);
				}
			}

			/// <summary>What to do with a newly calculated value. Normally it becomes the value of the member.</summary>
			protected virtual void Apply(T value) => Owner.SetCore(value, MemberName);

			/// <summary>
			/// Called in place of Set when the member is assigned to.
			/// </summary>
			/// <returns>True when the value of the member changed.</returns>
			public bool Write(object written)
			{
				if (_writing)
				{
					// the write back function assigned to its own member. The recalculation that follows decides the value.
					return false;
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
				if (!Equals(before, after))
					return true;
				if (!Equals(after, written))
					Owner.NotifyRefused(MemberName);
				return false;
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
		private Dictionary<string, Func<object, bool>> _writers = new Dictionary<string, Func<object, bool>>();
		// the Define and Compute members that haven't been calculated yet, by name.
		// the commands made by the Command method, by the name of their property.
		private Dictionary<string, object> _commands;
		// the actions of the Whens that name a property, by that name.
		private Dictionary<string, Action> _watchers;
		private Dictionary<string, Definition> _dormant;
		// the thread the view model was created on and the way back to it, when that thread has one (a user interface thread does).
		private readonly SynchronizationContext _context = SynchronizationContext.Current;
		private readonly int _threadId = Environment.CurrentManagedThreadId;
		#region IDisposable
		private List<Definition> _definitions = new List<Definition>();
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
					foreach (var definition in _definitions)
						definition.Unsubscribe();
					_watchers = null;					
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

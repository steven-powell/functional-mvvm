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
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace FunctionalMVVM
{
	/// <summary>
	/// A view model whose properties don't have to be declared, like ExpandoObject. A property comes into being when it's first set, either by name
	/// with the indexer (<c>vm["FirstName"] = "Marie"</c>) or as a member of a dynamic (<c>vm.FirstName = "Marie"</c>). A property that hasn't been set reads as null.
	/// In WPF bind to them like any other property, <c>{Binding FirstName}</c>, or through the indexer, <c>{Binding [FirstName]}</c>.
	/// It can be used as it is or as a base class; properties declared on a subclass work as normal and can be reached by name as well when they use Get and Set.
	/// </summary>
	public class DynamicViewModel : BaseViewModel, IDynamicMetaObjectProvider
	{
		/// <summary>
		/// Gets or sets the property named <paramref name="name"/>.
		/// </summary>
		public object this[string name]
		{
			get => Get<object>(null, CheckName(name));
			set => Set(value, CheckName(name));
		}

		/// <summary>
		/// The names of the properties that currently have a value.
		/// </summary>
		public IEnumerable<string> GetPropertyNames() => ValueNames.ToList();

		/// <summary>
		/// Defines the property named <paramref name="name"/> with an <paramref name="expression"/>, as Define does. Dynamic properties have to be read through
		/// the indexer in the expression, such as <c>() => (string)vm["FirstName"] + " " + (string)vm["LastName"]</c>, and are tracked when the name is a constant.
		/// </summary>
		public void DefineProperty<T>(string name, Expression<Func<T>> expression)
			=> Define(CheckName(name), expression);

		/// <summary>
		/// Defines a calculated property that can also be assigned to, as the writable Define does.
		/// </summary>
		public void DefineProperty<T>(string name, Expression<Func<T>> expression, Action<T> writeBack)
			=> Define(CheckName(name), expression, writeBack);

		/// <summary>
		/// Defines the property named <paramref name="name"/> with a <paramref name="function"/> of any number of statements, as Compute does.
		/// Every property it reads is tracked, whether through the indexer or as a member of a dynamic.
		/// </summary>
		public void ComputeProperty<T>(string name, Func<T> function)
			=> Compute(CheckName(name), function);

		/// <summary>
		/// Defines a property with a function that can also be assigned to, as the writable Compute does.
		/// </summary>
		public void ComputeProperty<T>(string name, Func<T> function, Action<T> writeBack)
			=> Compute(CheckName(name), function, writeBack);

		/// <summary>
		/// Validates the property named <paramref name="name"/> with <paramref name="validationFunc"/>, as Validate does.
		/// </summary>
		public void ValidateProperty(string name, Func<object> validationFunc)
			=> Validate(CheckName(name), validationFunc);

		/// <inheritdoc/>
		protected override void OnValueChanged(string memberName)
		{
			// bindings that go through the indexer, {Binding [FirstName]}, listen for this name. It can't say which property changed.
			RaisePropertyChanged(IndexerName);
		}

		private static string CheckName(string name)
		{
			if (string.IsNullOrEmpty(name))
				throw new ArgumentException("A property name is required.", nameof(name));
			return name;
		}

		private const string IndexerName = "Item[]";

		#region IDynamicMetaObjectProvider
		DynamicMetaObject IDynamicMetaObjectProvider.GetMetaObject(Expression parameter) => new MetaObject(parameter, this);

		/// <summary>
		/// Tells the dynamic language runtime (and through it C#'s dynamic and WPF's bindings) how to read and write members:
		/// a member that's really declared on the class is used when there is one, anything else goes to the indexer.
		/// </summary>
		private sealed class MetaObject : DynamicMetaObject
		{
			public MetaObject(Expression expression, DynamicViewModel value)
				: base(expression, BindingRestrictions.Empty, value)
			{
			}

			public override DynamicMetaObject BindGetMember(GetMemberBinder binder)
			{
				var read = Expression.Call(Expression.Convert(Expression, LimitType), _getItem, Expression.Constant(binder.Name));
				return binder.FallbackGetMember(this, new DynamicMetaObject(read, TypeRestriction()));
			}

			public override DynamicMetaObject BindSetMember(SetMemberBinder binder, DynamicMetaObject value)
			{
				// an assignment is an expression too, and its result is the value assigned.
				var assigned = Expression.Variable(typeof(object), "assigned");
				var write = Expression.Block(
					new[] { assigned },
					Expression.Assign(assigned, Expression.Convert(value.Expression, typeof(object))),
					Expression.Call(Expression.Convert(Expression, LimitType), _setItem, Expression.Constant(binder.Name), assigned),
					assigned);
				return binder.FallbackSetMember(this, value, new DynamicMetaObject(write, TypeRestriction()));
			}

			public override IEnumerable<string> GetDynamicMemberNames() => ((DynamicViewModel)Value).GetPropertyNames();

			private BindingRestrictions TypeRestriction() => BindingRestrictions.GetTypeRestriction(Expression, LimitType);

			private static readonly PropertyInfo _indexer = typeof(DynamicViewModel).GetProperty("Item", new[] { typeof(string) });
			private static readonly MethodInfo _getItem = _indexer.GetMethod;
			private static readonly MethodInfo _setItem = _indexer.SetMethod;
		}
		#endregion
	}
}

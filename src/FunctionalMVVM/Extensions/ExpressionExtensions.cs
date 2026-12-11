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
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq.Expressions;
using System.Reflection;

namespace FunctionalMVVM.Extensions
{
	/// <summary>
	/// One property or field read in a <see cref="MemberPath"/>.
	/// </summary>
	internal sealed class PathStep
	{
		public PathStep(MemberInfo member)
		{
			_property = member as PropertyInfo;
			_field = member as FieldInfo;
			Name = member.Name;
			IsStatic = _property != null ? _property.GetMethod?.IsStatic == true : _field.IsStatic;
			Notifies = _property != null;
			ValueType = _property != null ? _property.PropertyType : _field.FieldType;
		}

		/// <summary>
		/// A read of a <see cref="DynamicViewModel"/> property through its indexer, such as <c>this["FirstName"]</c>.
		/// </summary>
		public PathStep(string dynamicName)
		{
			Name = dynamicName;
			Notifies = true;
			ValueType = typeof(object);
		}

		public string Name { get; }
		public bool IsStatic { get; }
		/// <summary>True when a change to the member can be announced with PropertyChanged. Fields can't.</summary>
		public bool Notifies { get; }
		public Type ValueType { get; }

		public object Read(object owner)
		{
			if (_property != null)
				return _property.GetValue(IsStatic ? null : owner);
			if (_field != null)
				return _field.GetValue(IsStatic ? null : owner);
			return ((DynamicViewModel)owner)[Name];
		}

		private readonly PropertyInfo _property;
		private readonly FieldInfo _field;
	}

	/// <summary>
	/// A chain of property and field reads found in an expression, such as <c>this.Customer.Address.City</c>.
	/// The chain starts from one of the expression's roots ('this' or an object holding captured variables), or from nothing when the first member is static.
	/// </summary>
	internal sealed class MemberPath
	{
		public MemberPath(int rootIndex, PathStep[] steps)
		{
			RootIndex = rootIndex;
			Steps = steps;

			var type = steps[steps.Length - 1].ValueType;
			ReadLast = !type.IsValueType && !(type.IsSealed && !typeof(INotifyCollectionChanged).IsAssignableFrom(type));
		}

		/// <summary>Index of the root the chain starts from, or -1 when the first member is static.</summary>
		public int RootIndex { get; }
		public PathStep[] Steps { get; }
		/// <summary>False when the value of the last member can't be a collection (a string or a number, say) so there's no reason to read it.</summary>
		public bool ReadLast { get; }
	}

	/// <summary>
	/// Everything about a Define expression that's the same for every instance of a view model: the compiled calculation and the paths to track.
	/// The objects that differ between instances ('this' and captured variables) are passed in as roots.
	/// </summary>
	internal sealed class DefinitionTemplate<T>
	{
		public DefinitionTemplate(Func<object[], T> calculate, MemberPath[] paths)
		{
			Calculate = calculate;
			Paths = paths;
		}

		public Func<object[], T> Calculate { get; }
		public MemberPath[] Paths { get; }
	}

	internal static class ExpressionExtensions
	{
		/// <summary>
		/// Gets the template for <paramref name="expression"/> and the <paramref name="roots"/> to use it with.
		/// Compiling an expression is slow (milliseconds), so templates are kept and shared by every expression with the same shape.
		/// In practice that means a Define call compiles its expression for the first instance of a view model only.
		/// </summary>
		public static DefinitionTemplate<T> GetTemplate<T>(this Expression<Func<T>> expression, out object[] roots)
		{
			var keyBuilder = new KeyBuilder();
			keyBuilder.Visit(expression);
			roots = keyBuilder.Roots.ToArray();

			if (!keyBuilder.Cacheable)
				return BuildTemplate(expression);

			var key = new ExpressionKey(keyBuilder.Parts.ToArray());
			object cached;
			if (_templates.TryGetValue(key, out cached))
				return (DefinitionTemplate<T>)cached;

			var template = BuildTemplate(expression);
			_templates.TryAdd(key, template);
			return template;
		}

		private static DefinitionTemplate<T> BuildTemplate<T>(Expression<Func<T>> expression)
		{
			var rootsParameter = Expression.Parameter(typeof(object[]), "roots");
			var body = new RootRewriter(rootsParameter).Visit(expression.Body);
			var calculate = Expression.Lambda<Func<object[], T>>(body, rootsParameter).Compile();

			var pathFinder = new PathFinder(rootsParameter);
			pathFinder.Visit(body);

			return new DefinitionTemplate<T>(calculate, pathFinder.Paths.ToArray());
		}

		/// <summary>
		/// Constants that are part of an expression's shape. Any other constant is a root: an object that differs between instances.
		/// </summary>
		private static bool IsInline(object value)
		{
			if (value == null || value is string || value is decimal)
				return true;
			var type = value.GetType();
			return type.IsPrimitive || type.IsEnum;
		}

		private static readonly ConcurrentDictionary<ExpressionKey, object> _templates = new ConcurrentDictionary<ExpressionKey, object>();

		/// <summary>
		/// Describes the shape of an expression as a flat list so two expressions can be compared, and collects the expression's roots.
		/// Only node types known to be described completely are cacheable.
		/// </summary>
		private sealed class KeyBuilder : ExpressionVisitor
		{
			public readonly List<object> Parts = new List<object>();
			public readonly List<object> Roots = new List<object>();
			public bool Cacheable = true;

			public override Expression Visit(Expression node)
			{
				if (node == null)
				{
					Parts.Add(null);
					return null;
				}

				Parts.Add(node.NodeType);
				Parts.Add(node.Type);
				switch (node)
				{
					case ConstantExpression constant:
						if (IsInline(constant.Value))
							Parts.Add(InlineKey(constant.Value));
						else
						{
							Parts.Add(_rootMarker);
							Roots.Add(constant.Value);
						}
						return node;
					case ParameterExpression parameter:
						var index = _parameters.IndexOf(parameter);
						if (index < 0)
						{
							index = _parameters.Count;
							_parameters.Add(parameter);
						}
						Parts.Add(index);
						return node;
					case BinaryExpression binary:
						Parts.Add(binary.Method);
						Parts.Add(binary.IsLiftedToNull);
						break;
					case UnaryExpression unary:
						Parts.Add(unary.Method);
						break;
					case MethodCallExpression call:
						Parts.Add(call.Method);
						break;
					case MemberExpression member:
						Parts.Add(member.Member);
						break;
					case NewExpression create:
						Parts.Add(create.Constructor);
						Parts.Add(create.Arguments.Count);
						break;
					case TypeBinaryExpression typeBinary:
						Parts.Add(typeBinary.TypeOperand);
						break;
					case LambdaExpression lambda:
						Parts.Add(lambda.Parameters.Count);
						break;
					case NewArrayExpression newArray:
						Parts.Add(newArray.Expressions.Count);
						break;
					case InvocationExpression invocation:
						Parts.Add(invocation.Arguments.Count);
						break;
					case IndexExpression indexer:
						Parts.Add(indexer.Indexer);
						Parts.Add(indexer.Arguments.Count);
						break;
					case MemberInitExpression memberInit:
						Parts.Add(memberInit.Bindings.Count);
						break;
					case ListInitExpression listInit:
						Parts.Add(listInit.Initializers.Count);
						break;
					case ConditionalExpression _:
					case DefaultExpression _:
						break;
					default:
						// not a kind of node the C# compiler produces for a lambda. Carry on to collect the roots but don't share the result.
						Cacheable = false;
						break;
				}
				return base.Visit(node);
			}

			protected override MemberBinding VisitMemberBinding(MemberBinding node)
			{
				Parts.Add(node.BindingType);
				Parts.Add(node.Member);
				var memberBinding = node as MemberMemberBinding;
				if (memberBinding != null)
					Parts.Add(memberBinding.Bindings.Count);
				var listBinding = node as MemberListBinding;
				if (listBinding != null)
					Parts.Add(listBinding.Initializers.Count);
				return base.VisitMemberBinding(node);
			}

			protected override ElementInit VisitElementInit(ElementInit node)
			{
				Parts.Add(node.AddMethod);
				Parts.Add(node.Arguments.Count);
				return base.VisitElementInit(node);
			}

			private static object InlineKey(object value)
			{
				// 0.0 and -0.0 are equal but calculate differently, so compare floating point constants by their bits.
				if (value is double)
					return BitConverter.DoubleToInt64Bits((double)value);
				if (value is float)
					return BitConverter.DoubleToInt64Bits((float)value);
				return value;
			}

			private readonly List<ParameterExpression> _parameters = new List<ParameterExpression>();
			private static readonly object _rootMarker = new object();
		}

		private sealed class ExpressionKey : IEquatable<ExpressionKey>
		{
			public ExpressionKey(object[] parts)
			{
				_parts = parts;
				var hash = 17;
				foreach (var part in parts)
					hash = unchecked(hash * 31 + (part == null ? 0 : part.GetHashCode()));
				_hash = hash;
			}

			public bool Equals(ExpressionKey other)
			{
				if (other == null || other._hash != _hash || other._parts.Length != _parts.Length)
					return false;
				for (var i = 0; i < _parts.Length; i++)
					if (!Equals(_parts[i], other._parts[i]))
						return false;
				return true;
			}

			public override bool Equals(object obj) => Equals(obj as ExpressionKey);
			public override int GetHashCode() => _hash;

			private readonly object[] _parts;
			private readonly int _hash;
		}

		/// <summary>
		/// Replaces each root with a read from the roots array, in the order <see cref="KeyBuilder"/> collects them.
		/// </summary>
		private sealed class RootRewriter : ExpressionVisitor
		{
			public RootRewriter(ParameterExpression roots)
			{
				_roots = roots;
			}

			protected override Expression VisitConstant(ConstantExpression node)
			{
				if (IsInline(node.Value))
					return node;
				return Expression.Convert(Expression.ArrayIndex(_roots, Expression.Constant(_next++)), node.Type);
			}

			private readonly ParameterExpression _roots;
			private int _next;
		}

		/// <summary>
		/// Finds every chain of property and field reads that starts from a root or a static member.
		/// </summary>
		private sealed class PathFinder : ExpressionVisitor
		{
			public PathFinder(ParameterExpression roots)
			{
				_roots = roots;
			}

			public List<MemberPath> Paths { get; } = new List<MemberPath>();

			protected override Expression VisitMember(MemberExpression node)
			{
				MemberPath path;
				if (TryGetPath(node, out path))
				{
					// the whole chain is covered by the path so there's nothing more to find inside it.
					Paths.Add(path);
					return node;
				}

				// the chain runs into something that can't be read up front (a lambda parameter, a method call, an indexer...).
				// Keep looking inside it for chains that can.
				return base.VisitMember(node);
			}

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				MemberPath path;
				if (IsDynamicRead(node) && TryGetPath(node, out path))
				{
					Paths.Add(path);
					return node;
				}
				return base.VisitMethodCall(node);
			}

			/// <summary>
			/// True for a read of a dynamic property by name, such as <c>this["FirstName"]</c>. The name has to be a constant to know what to track.
			/// </summary>
			private static bool IsDynamicRead(Expression node)
			{
				var call = node as MethodCallExpression;
				return call != null
					&& call.Method == _dynamicIndexer
					&& call.Arguments[0] is ConstantExpression
					&& ((ConstantExpression)call.Arguments[0]).Value != null;
			}

			private static readonly MethodInfo _dynamicIndexer = typeof(DynamicViewModel).GetProperty("Item", new[] { typeof(string) }).GetMethod;

			private bool TryGetPath(Expression node, out MemberPath path)
			{
				path = null;
				var steps = new List<PathStep>();
				Expression current = node;
				while (true)
				{
					// casts don't change which object is being read.
					while (current.NodeType == ExpressionType.Convert || current.NodeType == ExpressionType.ConvertChecked || current.NodeType == ExpressionType.TypeAs)
						current = ((UnaryExpression)current).Operand;

					var member = current as MemberExpression;
					if (member != null)
					{
						steps.Add(new PathStep(member.Member));
						if (member.Expression == null)
						{
							// static member.
							steps.Reverse();
							path = new MemberPath(-1, steps.ToArray());
							return true;
						}
						current = member.Expression;
						continue;
					}

					if (IsDynamicRead(current))
					{
						var call = (MethodCallExpression)current;
						steps.Add(new PathStep((string)((ConstantExpression)call.Arguments[0]).Value));
						current = call.Object;
						continue;
					}

					// a read from the roots array is 'this' or the object holding captured variables.
					var arrayIndex = current as BinaryExpression;
					if (arrayIndex == null || arrayIndex.NodeType != ExpressionType.ArrayIndex || arrayIndex.Left != _roots)
						return false;

					steps.Reverse();
					path = new MemberPath((int)((ConstantExpression)arrayIndex.Right).Value, steps.ToArray());
					return true;
				}
			}

			private readonly ParameterExpression _roots;
		}
	}
}

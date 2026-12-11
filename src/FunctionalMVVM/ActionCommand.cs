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
using System.Globalization;
using System.Windows.Input;

namespace FunctionalMVVM
{
	/// <summary>
	/// An ICommand that runs a method. An Action converts to one implicitly, and so does the constructor's argument: <c>Save = new ActionCommand(DoSave);</c>
	/// </summary>
	public class ActionCommand : ICommand
	{
		/// <param name="execute">What the command does.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment. Leave it out for a command that always can.
		/// Call <see cref="RaiseCanExecuteChanged"/> when its answer changes.</param>
		public ActionCommand(Action execute, Func<bool> canExecute = null)
		{
			_execute = execute ?? throw new ArgumentNullException(nameof(execute));
			_canExecute = canExecute;
		}

		/// <summary>Raised when whether the command can be used may have changed.</summary>
		public event EventHandler CanExecuteChanged;

		/// <summary>True when the command can be used at the moment.</summary>
		public bool CanExecute() => _canExecute == null || _canExecute();

		/// <summary>Runs the command.</summary>
		public void Execute() => _execute();

		/// <summary>Tells whatever the command is bound to, a button say, to ask <see cref="CanExecute()"/> again.</summary>
		public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

		bool ICommand.CanExecute(object parameter) => CanExecute();
		void ICommand.Execute(object parameter) => Execute();

		/// <summary>Makes a command that runs <paramref name="execute"/>. A null Action gives a null command.</summary>
		public static implicit operator ActionCommand(Action execute) => execute == null ? null : new ActionCommand(execute);

		private readonly Action _execute;
		private readonly Func<bool> _canExecute;
	}

	/// <summary>
	/// An ICommand that runs a method which takes the command's parameter, the CommandParameter of a button for instance.
	/// </summary>
	/// <typeparam name="T">The type of the parameter. A parameter of another type is converted when it can be, so <c>CommandParameter="5"</c> in XAML works for a <c>ActionCommand&lt;int&gt;</c>.</typeparam>
	public class ActionCommand<T> : ICommand
	{
		/// <param name="execute">What the command does with its parameter.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment with a given parameter. Leave it out for a command that always can.
		/// Call <see cref="RaiseCanExecuteChanged"/> when its answer changes.</param>
		public ActionCommand(Action<T> execute, Func<T, bool> canExecute = null)
		{
			_execute = execute ?? throw new ArgumentNullException(nameof(execute));
			_canExecute = canExecute;
		}

		/// <summary>Raised when whether the command can be used may have changed.</summary>
		public event EventHandler CanExecuteChanged;

		/// <summary>True when the command can be used at the moment with <paramref name="parameter"/>.</summary>
		public bool CanExecute(T parameter) => _canExecute == null || _canExecute(parameter);

		/// <summary>Runs the command with <paramref name="parameter"/>.</summary>
		public void Execute(T parameter) => _execute(parameter);

		/// <summary>Tells whatever the command is bound to, a button say, to ask <see cref="CanExecute(T)"/> again.</summary>
		public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

		// a parameter that can't be made into a T means the command can't be used, rather than an exception while a view is still being put together.
		bool ICommand.CanExecute(object parameter)
		{
			T value;
			return TryConvert(parameter, out value) && CanExecute(value);
		}

		void ICommand.Execute(object parameter)
		{
			T value;
			if (!TryConvert(parameter, out value))
				throw new ArgumentException($"The command takes a {typeof(T).Name} but was given a {parameter.GetType().Name} that can't be converted to one.", nameof(parameter));
			Execute(value);
		}

		internal static bool TryConvert(object parameter, out T value)
		{
			if (parameter is T typed)
			{
				value = typed;
				return true;
			}

			// no parameter. WPF asks CanExecute before a bound CommandParameter has its value, so for an int this is 0 rather than an error.
			value = default;
			if (parameter == null)
				return true;

			// XAML gives a literal CommandParameter as a string.
			var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
			try
			{
				if (target.IsEnum)
				{
					var text = parameter as string;
					value = (T)(text != null ? Enum.Parse(target, text, true) : Enum.ToObject(target, parameter));
				}
				else
					value = (T)Convert.ChangeType(parameter, target, CultureInfo.InvariantCulture);
				return true;
			}
			catch (Exception e) when (e is InvalidCastException || e is FormatException || e is OverflowException || e is ArgumentException)
			{
				return false;
			}
		}

		/// <summary>Makes a command that runs <paramref name="execute"/>. A null Action gives a null command.</summary>
		public static implicit operator ActionCommand<T>(Action<T> execute) => execute == null ? null : new ActionCommand<T>(execute);

		private readonly Action<T> _execute;
		private readonly Func<T, bool> _canExecute;
	}
}

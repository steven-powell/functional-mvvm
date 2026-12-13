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
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace FunctionalMVVM
{
	/// <summary>
	/// An ICommand that runs an async method. While a run is still going the command can't be used, so a second press of a button doesn't start the work twice.
	/// </summary>
	public class AsyncCommand : ICommand, INotifyPropertyChanged
	{
		/// <param name="execute">What the command does.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment. Leave it out for a command that always can.
		/// Call <see cref="RaiseCanExecuteChanged"/> when its answer changes.</param>
		/// <param name="allowConcurrent">True for a command that stays usable while a run of it is still going, a Stop button for instance.</param>
		public AsyncCommand(Func<Task> execute, Func<bool> canExecute = null, bool allowConcurrent = false)
		{
			_execute = execute ?? throw new ArgumentNullException(nameof(execute));
			_canExecute = canExecute;
			_allowConcurrent = allowConcurrent;
		}

		/// <summary>Raised when whether the command can be used may have changed, which includes a run starting and finishing.</summary>
		public event EventHandler CanExecuteChanged;

		/// <summary>Raised for <see cref="IsRunning"/>.</summary>
		public event PropertyChangedEventHandler PropertyChanged;

		/// <summary>True while a run of the command is still going.</summary>
		public bool IsRunning => _running > 0;

		/// <summary>True when the command can be used at the moment.</summary>
		public bool CanExecute() => (_allowConcurrent || _running == 0) && (_canExecute == null || _canExecute());

		/// <summary>
		/// Runs the command. The task ends when the run does, and carries any exception from it.
		/// Does nothing when a run is still going, unless the command allows more than one at a time.
		/// </summary>
		/// <returns>True when the command ran, false when it was skipped because a run was still going.</returns>
		public async Task<bool> ExecuteAsync()
		{
			if (!_allowConcurrent && _running > 0)
				return false;
			await Run(_execute);
			return true;
		}

		/// <summary>Tells whatever the command is bound to, a button say, to ask <see cref="CanExecute()"/> again.</summary>
		public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

		bool ICommand.CanExecute(object parameter) => CanExecute();

		// async void, so an exception from the run is thrown where the command was invoked from: on the UI thread, as one from an ordinary command would be.
		async void ICommand.Execute(object parameter) => await ExecuteAsync();

		/// <summary>Makes a command that runs <paramref name="execute"/>. A null function gives a null command.</summary>
		public static implicit operator AsyncCommand(Func<Task> execute) => execute == null ? null : new AsyncCommand(execute);

		// shared with AsyncCommand<T>, which hands over a function that already holds its parameter.
		internal async Task Run(Func<Task> execute)
		{
			if (Interlocked.Increment(ref _running) == 1)
				RunningChanged();
			try
			{
				var task = execute();
				if (task != null)
					await task;
			}
			finally
			{
				if (Interlocked.Decrement(ref _running) == 0)
					RunningChanged();
			}
		}

		private void RunningChanged()
		{
			PropertyChanged?.Invoke(this, _isRunningChanged);
			if (!_allowConcurrent)
				RaiseCanExecuteChanged();
		}

		private static readonly PropertyChangedEventArgs _isRunningChanged = new PropertyChangedEventArgs(nameof(IsRunning));
		private readonly Func<Task> _execute;
		private readonly Func<bool> _canExecute;
		private readonly bool _allowConcurrent;
		private int _running;
	}

	/// <summary>
	/// An ICommand that runs an async method which takes the command's parameter. While a run is still going the command can't be used.
	/// </summary>
	/// <typeparam name="T">The type of the parameter. A parameter of another type is converted when it can be, as <see cref="ActionCommand{T}"/> does.</typeparam>
	public class AsyncCommand<T> : ICommand, INotifyPropertyChanged
	{
		/// <param name="execute">What the command does with its parameter.</param>
		/// <param name="canExecute">Says whether the command can be used at the moment with a given parameter. Leave it out for a command that always can.
		/// Call <see cref="RaiseCanExecuteChanged"/> when its answer changes.</param>
		/// <param name="allowConcurrent">True for a command that stays usable while a run of it is still going.</param>
		public AsyncCommand(Func<T, Task> execute, Func<T, bool> canExecute = null, bool allowConcurrent = false)
		{
			_execute = execute ?? throw new ArgumentNullException(nameof(execute));
			_canExecute = canExecute;
			_allowConcurrent = allowConcurrent;
		}

		/// <summary>Raised when whether the command can be used may have changed, which includes a run starting and finishing.</summary>
		public event EventHandler CanExecuteChanged;

		/// <summary>Raised for <see cref="IsRunning"/>.</summary>
		public event PropertyChangedEventHandler PropertyChanged;

		/// <summary>True while a run of the command is still going.</summary>
		public bool IsRunning => _running > 0;

		/// <summary>True when the command can be used at the moment with <paramref name="parameter"/>.</summary>
		public bool CanExecute(T parameter) => (_allowConcurrent || _running == 0) && (_canExecute == null || _canExecute(parameter));

		/// <summary>
		/// Runs the command with <paramref name="parameter"/>. The task ends when the run does, and carries any exception from it.
		/// Does nothing when a run is still going, unless the command allows more than one at a time.
		/// </summary>
		/// <returns>True when the command ran, false when it was skipped because a run was still going.</returns>
		public async Task<bool> ExecuteAsync(T parameter)
		{
			if (!_allowConcurrent && _running > 0)
				return false;
			await Run(parameter);
			return true;
		}

		/// <summary>Tells whatever the command is bound to, a button say, to ask <see cref="CanExecute(T)"/> again.</summary>
		public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

		bool ICommand.CanExecute(object parameter)
		{
			T value;
			return ActionCommand<T>.TryConvert(parameter, out value) && CanExecute(value);
		}

		async void ICommand.Execute(object parameter)
		{
			T value;
			if (!ActionCommand<T>.TryConvert(parameter, out value))
				throw new ArgumentException($"The command takes a {typeof(T).Name} but was given a {parameter.GetType().Name} that can't be converted to one.", nameof(parameter));
			await ExecuteAsync(value);
		}

		/// <summary>Makes a command that runs <paramref name="execute"/>. A null function gives a null command.</summary>
		public static implicit operator AsyncCommand<T>(Func<T, Task> execute) => execute == null ? null : new AsyncCommand<T>(execute);

		private async Task Run(T parameter)
		{
			if (Interlocked.Increment(ref _running) == 1)
				RunningChanged();
			try
			{
				var task = _execute(parameter);
				if (task != null)
					await task;
			}
			finally
			{
				if (Interlocked.Decrement(ref _running) == 0)
					RunningChanged();
			}
		}

		private void RunningChanged()
		{
			PropertyChanged?.Invoke(this, _isRunningChanged);
			if (!_allowConcurrent)
				RaiseCanExecuteChanged();
		}

		private static readonly PropertyChangedEventArgs _isRunningChanged = new PropertyChangedEventArgs(nameof(IsRunning));
		private readonly Func<T, Task> _execute;
		private readonly Func<T, bool> _canExecute;
		private readonly bool _allowConcurrent;
		private int _running;
	}
}

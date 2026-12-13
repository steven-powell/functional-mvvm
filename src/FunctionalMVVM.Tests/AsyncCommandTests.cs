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
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace FunctionalMVVM.Tests
{
	public class Downloader : BaseViewModel
	{
		// each run waits here until the test lets it finish.
		public List<TaskCompletionSource<bool>> Runs { get; } = new List<TaskCompletionSource<bool>>();
		public List<string> Fetched { get; } = new List<string>();
		public int Stops;
		public int Resets;

		public bool IsOnline { get => Get(true); set { if (Set(value)) Download.RaiseCanExecuteChanged(); } }

		public AsyncCommand Download => Command(DownloadAsync, () => IsOnline);
		public AsyncCommand Stop => Command(StopAsync, allowConcurrent: true);
		public AsyncCommand<string> Fetch => Command<string>(FetchAsync, url => url != "");
		public AsyncCommand<int> Retry => Command<int>(async times => { await Wait(); Stops += times; });
		public AsyncCommand Refresh => Command(async () => { await Wait(); Resets++; });

		// a method that returns nothing still gets an ordinary command.
		public ActionCommand Reset => Command(DoReset);

		private Task DownloadAsync() => Wait();
		private async Task StopAsync() { await Wait(); Stops++; }
		private async Task FetchAsync(string url) { await Wait(); Fetched.Add(url); }
		private void DoReset() => Resets++;

		private Task Wait()
		{
			var run = new TaskCompletionSource<bool>();
			Runs.Add(run);
			return run.Task;
		}
	}

	[TestClass]
	public class AsyncCommandTests
	{
		[TestMethod]
		public async Task CommandCantBeUsedWhileItIsRunning()
		{
			var vm = new Downloader();
			var changes = 0;
			vm.Download.CanExecuteChanged += (s, e) => changes++;

			Assert.IsTrue(vm.Download.CanExecute());
			Assert.IsFalse(vm.Download.IsRunning);

			var run = vm.Download.ExecuteAsync();
			Assert.IsTrue(vm.Download.IsRunning);
			Assert.IsFalse(vm.Download.CanExecute());
			Assert.IsFalse(((ICommand)vm.Download).CanExecute(null));
			Assert.AreEqual(1, changes);

			vm.Runs[0].SetResult(true);
			await run;
			Assert.IsFalse(vm.Download.IsRunning);
			Assert.IsTrue(vm.Download.CanExecute());
			Assert.AreEqual(2, changes);
		}

		[TestMethod]
		public async Task ASecondExecuteWhileRunningDoesNotStartTheWorkAgain()
		{
			var vm = new Downloader();

			var first = vm.Download.ExecuteAsync();
			var second = vm.Download.ExecuteAsync();
			((ICommand)vm.Download).Execute(null);

			Assert.AreEqual(1, vm.Runs.Count);
			// the skipped one is finished already, and says that it didn't run.
			Assert.IsTrue(second.IsCompleted);
			Assert.IsFalse(await second);

			vm.Runs[0].SetResult(true);
			Assert.IsTrue(await first);

			// and once it has finished it can be run again.
			var third = vm.Download.ExecuteAsync();
			Assert.AreEqual(2, vm.Runs.Count);
			vm.Runs[1].SetResult(true);
			Assert.IsTrue(await third);
		}

		[TestMethod]
		public async Task ExecuteAsyncSaysWhetherACommandWithAParameterRan()
		{
			var vm = new Downloader();

			var first = vm.Fetch.ExecuteAsync("a.png");
			Assert.IsFalse(await vm.Fetch.ExecuteAsync("b.png"));

			vm.Runs[0].SetResult(true);
			Assert.IsTrue(await first);
			CollectionAssert.AreEqual(new[] { "a.png" }, vm.Fetched);
		}

		[TestMethod]
		public async Task IsRunningRaisesPropertyChanged()
		{
			var vm = new Downloader();
			var seen = new List<bool>();
			vm.Download.PropertyChanged += (s, e) =>
			{
				Assert.AreEqual(nameof(AsyncCommand.IsRunning), e.PropertyName);
				seen.Add(vm.Download.IsRunning);
			};

			var run = vm.Download.ExecuteAsync();
			vm.Runs[0].SetResult(true);
			await run;

			CollectionAssert.AreEqual(new[] { true, false }, seen);
		}

		[TestMethod]
		public async Task ConcurrentCommandStaysUsableWhileRunning()
		{
			var vm = new Downloader();
			var changes = 0;
			vm.Stop.CanExecuteChanged += (s, e) => changes++;

			var first = vm.Stop.ExecuteAsync();
			Assert.IsTrue(vm.Stop.IsRunning);
			Assert.IsTrue(vm.Stop.CanExecute());

			var second = vm.Stop.ExecuteAsync();
			Assert.AreEqual(2, vm.Runs.Count);

			// still running until the last of them has finished.
			vm.Runs[0].SetResult(true);
			await first;
			Assert.IsTrue(vm.Stop.IsRunning);

			vm.Runs[1].SetResult(true);
			Assert.IsTrue(await second);
			Assert.IsFalse(vm.Stop.IsRunning);
			Assert.AreEqual(2, vm.Stops);

			// whether it can be used never changed.
			Assert.AreEqual(0, changes);
		}

		[TestMethod]
		public async Task CanExecuteFunctionIsStillAsked()
		{
			var vm = new Downloader();
			var changes = 0;
			vm.Download.CanExecuteChanged += (s, e) => changes++;

			vm.IsOnline = false;
			Assert.IsFalse(vm.Download.CanExecute());
			Assert.AreEqual(1, changes);

			vm.IsOnline = true;
			var run = vm.Download.ExecuteAsync();
			vm.IsOnline = false;
			vm.Runs[0].SetResult(true);
			await run;

			// finished, but still not usable.
			Assert.IsFalse(vm.Download.CanExecute());
		}

		[TestMethod]
		public async Task AnExceptionReachesTheAwaiterAndTheCommandCanBeUsedAgain()
		{
			var command = new AsyncCommand(async () =>
			{
				await Task.Yield();
				throw new InvalidOperationException("no network");
			});

			var e = await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => command.ExecuteAsync());
			Assert.AreEqual("no network", e.Message);
			Assert.IsFalse(command.IsRunning);
			Assert.IsTrue(command.CanExecute());
		}

		[TestMethod]
		public async Task AnExceptionThrownBeforeTheFirstAwaitIsTreatedTheSame()
		{
			var command = new AsyncCommand(() => throw new InvalidOperationException("no network"));

			await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => command.ExecuteAsync());
			Assert.IsFalse(command.IsRunning);
			Assert.IsTrue(command.CanExecute());
		}

		[TestMethod]
		public void AnExceptionFromICommandExecuteIsThrownOnTheCallersContext()
		{
			ICommand command = new AsyncCommand(() => throw new InvalidOperationException("no network"));
			var context = new RecordingContext();
			var before = SynchronizationContext.Current;
			SynchronizationContext.SetSynchronizationContext(context);
			try
			{
				// nothing is thrown here: it's posted to the context, which for WPF is the dispatcher.
				command.Execute(null);
			}
			finally
			{
				SynchronizationContext.SetSynchronizationContext(before);
			}

			Assert.AreEqual(1, context.Posted.Count);
			Assert.ThrowsException<InvalidOperationException>(() => context.Posted[0]());
		}

		[TestMethod]
		public async Task ParameterIsPassedToTheMethod()
		{
			var vm = new Downloader();

			var run = vm.Fetch.ExecuteAsync("a.png");
			Assert.IsTrue(vm.Fetch.IsRunning);
			Assert.IsFalse(vm.Fetch.CanExecute("b.png"));

			vm.Runs[0].SetResult(true);
			await run;
			CollectionAssert.AreEqual(new[] { "a.png" }, vm.Fetched);
			Assert.IsTrue(vm.Fetch.CanExecute("b.png"));
			Assert.IsFalse(vm.Fetch.CanExecute(""));
		}

		[TestMethod]
		public void ICommandParameterIsConverted()
		{
			var vm = new Downloader();
			ICommand retry = vm.Retry;

			Assert.IsTrue(retry.CanExecute("3"));
			Assert.IsFalse(retry.CanExecute("three"));

			retry.Execute("3");
			Assert.IsTrue(vm.Retry.IsRunning);
			Assert.IsFalse(retry.CanExecute("3"));

			vm.Runs[0].SetResult(true);
			Assert.IsFalse(vm.Retry.IsRunning);
			Assert.AreEqual(3, vm.Stops);
		}

		[TestMethod]
		public void CommandMethodReturnsTheSameAsyncCommandEveryTime()
		{
			var vm = new Downloader();

			Assert.AreSame(vm.Download, vm.Download);
			Assert.AreSame(vm.Fetch, vm.Fetch);
			Assert.AreNotSame(vm.Download, vm.Stop);
			Assert.AreNotSame(vm.Download, new Downloader().Download);
		}

		[TestMethod]
		public void CommandMethodPicksTheKindOfCommandFromTheMethod()
		{
			var vm = new Downloader();

			// an async lambda gets an AsyncCommand, a method that returns nothing an ActionCommand.
			((ICommand)vm.Refresh).Execute(null);
			Assert.IsTrue(vm.Refresh.IsRunning);
			vm.Runs[0].SetResult(true);
			Assert.AreEqual(1, vm.Resets);

			vm.Reset.Execute();
			Assert.AreEqual(2, vm.Resets);
		}

		[TestMethod]
		public async Task AFunctionConvertsToAnAsyncCommand()
		{
			var ran = 0;
			Func<Task> work = () => { ran++; return Task.CompletedTask; };
			AsyncCommand command = work;
			AsyncCommand<int> counted = (Func<int, Task>)(count => { ran += count; return Task.CompletedTask; });

			await command.ExecuteAsync();
			await counted.ExecuteAsync(4);
			Assert.AreEqual(5, ran);

			Assert.IsNull((AsyncCommand)(Func<Task>)null);
			Assert.ThrowsException<ArgumentNullException>(() => new AsyncCommand(null));
			Assert.ThrowsException<ArgumentNullException>(() => new AsyncCommand<int>(null));
		}

		private class RecordingContext : SynchronizationContext
		{
			public List<Action> Posted { get; } = new List<Action>();
			public override void Post(SendOrPostCallback d, object state) => Posted.Add(() => d(state));
		}
	}
}

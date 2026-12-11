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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace FunctionalMVVM.Tests
{
	public class Watcher : BaseViewModel
	{
		public Contact Selected { get => Get<Contact>(); set => Set(value); }
		public int Count { get => Get(0); set => Set(value); }
		public string Other { get => Get(""); set => Set(value); }

		public readonly List<string> Names = new List<string>();
		public readonly List<int> Counts = new List<int>();

		public Watcher()
		{
			_names = When(() => Selected == null ? "nobody" : Selected.FirstName, name => Names.Add(name));
			When(() => Count, count => Counts.Add(count), runNow: true);
		}

		public void StopWatchingNames() => _names.Dispose();
		public void WhenWithoutAction() => When(() => Count, null);

		private readonly IDisposable _names;
	}

	/// <summary>
	/// A view model that keeps count of the threads its events were raised on.
	/// </summary>
	public class Meter : BaseViewModel
	{
		public int Reading { get => Get(0); set => Set(value); }
		public int Doubled => Get(0);
		public double LinesTotal => Get(0.0);
		public ObservableCollection<LineItem> Lines => GetCollection<LineItem>();

		public readonly ConcurrentQueue<KeyValuePair<string, int>> Raised = new ConcurrentQueue<KeyValuePair<string, int>>();

		public Meter()
		{
			Define(() => Doubled, () => Reading * 2);
			Define(() => LinesTotal, () => Lines.Sum(line => line.Price));
			PropertyChanged += (s, e) => Raised.Enqueue(new KeyValuePair<string, int>(e.PropertyName, Environment.CurrentManagedThreadId));
		}
	}

	/// <summary>
	/// Stands in for a user interface thread: one thread that everything sent or posted to the context runs on.
	/// </summary>
	public sealed class SingleThreadContext : SynchronizationContext, IDisposable
	{
		public SingleThreadContext()
		{
			_thread = new Thread(() =>
			{
				SetSynchronizationContext(this);
				foreach (var action in _queue.GetConsumingEnumerable())
					action();
			});
			_thread.IsBackground = true;
			_thread.Start();
		}

		public int ThreadId => _thread.ManagedThreadId;

		public override void Post(SendOrPostCallback d, object state) => _queue.Add(() => d(state));

		public override void Send(SendOrPostCallback d, object state)
		{
			if (Thread.CurrentThread == _thread)
			{
				d(state);
				return;
			}

			Exception error = null;
			using (var done = new ManualResetEventSlim())
			{
				_queue.Add(() =>
				{
					try { d(state); }
					catch (Exception e) { error = e; }
					finally { done.Set(); }
				});
				done.Wait();
			}
			if (error != null)
				throw error;
		}

		public T Run<T>(Func<T> function)
		{
			var result = default(T);
			Send(state => result = function(), null);
			return result;
		}

		public void Dispose() => _queue.CompleteAdding();

		private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
		private readonly Thread _thread;
	}

	[TestClass]
	public class ReactiveFeatureTests
	{
		// DeferRecalculation

		[TestMethod]
		public void DeferRecalculationRecalculatesOnceAtTheEnd()
		{
			var t = new Account();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual("No invoices", t.Status);
			var calculations = t.StatusCalculations;

			using (BaseViewModel.DeferRecalculation())
			{
				for (var i = 0; i < 5; i++)
					t.Invoices.Add(new Invoice() { Total = 10.0 });
				foreach (var invoice in t.Invoices)
					invoice.Total = 20.0;

				// held back: still the value from before.
				Assert.AreEqual("No invoices", t.Status);
				Assert.AreEqual(calculations, t.StatusCalculations);
			}

			Assert.AreEqual("5 unpaid, 100 owing", t.Status);
			Assert.AreEqual(calculations + 1, t.StatusCalculations);
		}

		[TestMethod]
		public void DeferRecalculationCoversDefineAsWellAsCompute()
		{
			var t = new Contact();
			var notifications = 0;
			t.PropertyChanged += (s, e) =>
			{
				if (e.PropertyName == nameof(Contact.FullName))
					notifications++;
			};

			using (BaseViewModel.DeferRecalculation())
			{
				t.FirstName = "Marie";
				t.LastName = "Curie";
				Assert.AreEqual(" ", t.FullName);
			}

			Assert.AreEqual("Marie Curie", t.FullName);
			Assert.AreEqual(1, notifications);
		}

		[TestMethod]
		public void DeferRecalculationCanBeNested()
		{
			var t = new Contact();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual(" ", t.FullName);
			using (BaseViewModel.DeferRecalculation())
			{
				using (BaseViewModel.DeferRecalculation())
					t.FirstName = "Marie";

				// the inner one ending doesn't release anything.
				Assert.AreEqual(" ", t.FullName);
				t.LastName = "Curie";
			}
			Assert.AreEqual("Marie Curie", t.FullName);
		}

		[TestMethod]
		public void DeferRecalculationReachesMembersThatDependOnOtherCalculatedMembers()
		{
			var t = new Contact();
			using (BaseViewModel.DeferRecalculation())
			{
				t.FirstName = "Marie";
				t.LastName = "Curie";
				t.NationalPhoneNumber = "999-999-9999";
			}
			// IsComplete is calculated from PhoneNumber, which is itself calculated.
			Assert.AreEqual("1-999-999-9999", t.PhoneNumber);
			Assert.IsTrue(t.IsComplete);
		}

		[TestMethod]
		public void MembersDefinedOrWrittenDuringADeferralAreNotHeldBack()
		{
			using (BaseViewModel.DeferRecalculation())
			{
				// a new view model gets its initial values.
				var contact = new Contact() { FirstName = "Marie" };
				Assert.AreEqual(1, contact.RegionCode);
				Assert.AreEqual("1-", contact.PhoneNumber);

				// assigning to a writable member takes effect at once.
				var person = new Person();
				person.FullName = "Marie Curie";
				Assert.AreEqual("Marie", person.FirstName);
				Assert.AreEqual("Marie Curie", person.FullName);
			}
		}

		// When

		[TestMethod]
		public void WhenRunsItsActionWhenTheValueChanges()
		{
			var t = new Watcher();
			Assert.AreEqual(0, t.Names.Count);

			var marie = new Contact() { FirstName = "Marie" };
			t.Selected = marie;
			marie.FirstName = "M.";
			t.Selected = null;
			CollectionAssert.AreEqual(new[] { "Marie", "M.", "nobody" }, t.Names);
		}

		[TestMethod]
		public void WhenDoesNotRunWhenTheValueStaysTheSame()
		{
			var t = new Watcher();
			t.Selected = new Contact() { FirstName = "Marie" };
			// a different contact, but the value being watched is the name.
			t.Selected = new Contact() { FirstName = "Marie" };
			t.Selected.LastName = "Curie";
			t.Other = "unrelated";
			CollectionAssert.AreEqual(new[] { "Marie" }, t.Names);
		}

		[TestMethod]
		public void WhenCanRunStraightAway()
		{
			var t = new Watcher();
			CollectionAssert.AreEqual(new[] { 0 }, t.Counts);
			t.Count = 3;
			CollectionAssert.AreEqual(new[] { 0, 3 }, t.Counts);
		}

		[TestMethod]
		public void WhenStopsWhenItsHandleIsDisposed()
		{
			var t = new Watcher();
			var marie = new Contact() { FirstName = "Marie" };
			t.Selected = marie;
			t.StopWatchingNames();

			marie.FirstName = "M.";
			t.Selected = null;
			CollectionAssert.AreEqual(new[] { "Marie" }, t.Names);

			// the other one carries on.
			t.Count = 1;
			CollectionAssert.AreEqual(new[] { 0, 1 }, t.Counts);
		}

		[TestMethod]
		public void WhenStopsWhenTheViewModelIsDisposed()
		{
			var t = new Watcher();
			t.Dispose();
			t.Count = 5;
			CollectionAssert.AreEqual(new[] { 0 }, t.Counts);
		}

		[TestMethod]
		public void WhenRunsOnceAfterADeferral()
		{
			var t = new Watcher();
			using (BaseViewModel.DeferRecalculation())
			{
				t.Count = 1;
				t.Count = 2;
				t.Count = 3;
				CollectionAssert.AreEqual(new[] { 0 }, t.Counts);
			}
			CollectionAssert.AreEqual(new[] { 0, 3 }, t.Counts);
		}

		[TestMethod]
		public void WhenRequiresAnAction()
		{
			var t = new Watcher();
			Assert.ThrowsException<ArgumentNullException>(() => t.WhenWithoutAction());
		}

		// threads

		[TestMethod]
		public void SetFromAnotherThreadIsCarriedOutOnTheOwningThread()
		{
			using (var context = new SingleThreadContext())
			{
				var t = context.Run(() => new Meter());

				// this thread isn't the one the view model was created on.
				Assert.AreNotEqual(context.ThreadId, Environment.CurrentManagedThreadId);
				t.Reading = 21;

				// done by the time Set returns.
				Assert.AreEqual(21, t.Reading);
				Assert.AreEqual(42, t.Doubled);

				var raised = t.Raised.ToArray();
				Assert.IsTrue(Array.Exists(raised, r => r.Key == nameof(Meter.Reading)));
				Assert.IsTrue(Array.Exists(raised, r => r.Key == nameof(Meter.Doubled)));
				foreach (var r in raised)
					Assert.AreEqual(context.ThreadId, r.Value, r.Key);
			}
		}

		[TestMethod]
		public void RecalculationCausedOnAnotherThreadIsCarriedOutOnTheOwningThread()
		{
			using (var context = new SingleThreadContext())
			{
				var t = context.Run(() => new Meter());
				var line = new LineItem();
				context.Run(() => { t.Lines.Add(line); return 0; });
				while (t.Raised.TryDequeue(out _)) { }

				// LineItem has nothing to do with threads: its event is raised right here.
				line.Price = 12.5;

				Assert.AreEqual(12.5, t.LinesTotal);
				var raised = t.Raised.ToArray();
				Assert.AreEqual(1, raised.Length);
				Assert.AreEqual(nameof(Meter.LinesTotal), raised[0].Key);
				Assert.AreEqual(context.ThreadId, raised[0].Value);
			}
		}

		[TestMethod]
		public void WithoutASynchronizationContextSetStaysOnTheCallingThread()
		{
			// test threads don't have one.
			Assert.IsNull(SynchronizationContext.Current);
			var t = new Meter();

			var threadId = 0;
			var thread = new Thread(() =>
			{
				threadId = Environment.CurrentManagedThreadId;
				t.Reading = 5;
			});
			thread.Start();
			thread.Join();

			Assert.AreEqual(5, t.Reading);
			foreach (var r in t.Raised)
				Assert.AreEqual(threadId, r.Value, r.Key);
		}

		// weak subscriptions

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static WeakReference CreateAndAbandonShipment(Settings settings, ObservableCollection<LineItem> lines)
		{
			var shipment = new Shipment(settings, lines);
			Assert.AreEqual("light", shipment.LocalTheme);
			Assert.AreEqual(1, shipment.LocalLineCount);
			return new WeakReference(shipment);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static WeakReference CreateAndAbandonBasket(ObservableCollection<LineItem> lines)
		{
			var basket = new Basket() { Lines = lines };
			Assert.AreEqual(10.0, basket.LinesTotal);
			return new WeakReference(basket);
		}

		private static void Collect()
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
		}

		[TestMethod]
		public void AViewModelIsNotKeptAliveByWhatItDependsOn()
		{
			// both outlive the view model and it was never disposed.
			var settings = new Settings();
			var lines = new ObservableCollection<LineItem>() { new LineItem() };

			var shipment = CreateAndAbandonShipment(settings, lines);
			Collect();
			Assert.IsFalse(shipment.IsAlive);

			// what's left behind is a listener with nothing to pass events on to. It takes itself off the event the next time it's raised.
			Assert.AreEqual(1, settings.SubscriberCount);
			settings.RaiseAllChanged();
			Assert.AreEqual(0, settings.SubscriberCount);

			GC.KeepAlive(lines);
		}

		[TestMethod]
		public void AViewModelIsNotKeptAliveByTheItemsOfACollection()
		{
			var line = new LineItem() { Price = 10.0 };
			var lines = new ObservableCollection<LineItem>() { line };

			var basket = CreateAndAbandonBasket(lines);
			Collect();
			Assert.IsFalse(basket.IsAlive);

			Assert.AreEqual(1, line.SubscriberCount);
			line.Price = 11.0;
			Assert.AreEqual(0, line.SubscriberCount);

			// and the collection's own event doesn't fail with nobody there.
			lines.Add(new LineItem());
		}

		[TestMethod]
		public void AViewModelThatIsStillReferencedKeepsWorking()
		{
			var settings = new Settings();
			var t = new Shipment(settings, new ObservableCollection<LineItem>());
			Collect();

			settings.Theme = "dark";
			settings.RaiseAllChanged();
			Assert.AreEqual("dark", t.LocalTheme);
		}
	}
}

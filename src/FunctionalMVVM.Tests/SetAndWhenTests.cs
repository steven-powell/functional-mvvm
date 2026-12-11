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

namespace FunctionalMVVM.Tests
{
	public class Form : BaseViewModel
	{
		public Form()
		{
			Compute(nameof(Summary), () => Title + " x" + Copies);
			When(nameof(Copies), () => CopiesChanges++);
			When<string>(nameof(Title), title => Titles.Add(title));
			When<string>(nameof(Summary), summary => Summaries.Add(summary));
			Stop = When(nameof(Paper), () => PaperChanges++);
		}

		public string Title { get => Get("Untitled"); set => Set(value); }
		public int Copies { get => Get(1); set => Set(value); }
		public int? Limit { get => Get<int?>(10); set => Set(value); }
		public string Paper { get => Get("A4"); set => Set(value); }
		public string Summary => Get("");
		public string Late => Get("");
		private string Secret { get => Get("hidden"); set => Set(value); }
		// a getter that can't be asked for its default.
		public int Broken { get => Get<List<int>>().Count; set => Set(new List<int>(new int[value])); }

		public int CopiesChanges;
		public int PaperChanges;
		public int LateCalculations;
		public readonly List<string> Titles = new List<string>();
		public readonly List<string> Summaries = new List<string>();
		public readonly List<string> Lates = new List<string>();
		public readonly IDisposable Stop;

		public bool SetTitle(string value) => Set(value, nameof(Title));
		public bool SetSecret(string value) => Set(value, nameof(Secret));
		public bool SetUndeclared(object value) => Set(value, "Undeclared");
		public IDisposable WatchTitleNow(List<string> seen) => When<string>(nameof(Title), seen.Add, runNow: true);
		public void WatchThenDefineLate()
		{
			When<string>(nameof(Late), Lates.Add);
			Compute(nameof(Late), () =>
			{
				LateCalculations++;
				return "late " + Title;
			});
		}
		public void WatchWithoutAnAction() => When(nameof(Title), null);
		public void WatchWithoutAName() => When(null, () => { });
	}

	[TestClass]
	public class SetAndWhenTests
	{
		[TestMethod]
		public void FirstSetToTheGettersDefaultIsNotAChange()
		{
			var t = new Form();
			var changed = new List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			Assert.IsFalse(t.SetTitle("Untitled"));
			t.Copies = 1;
			t.Limit = 10;
			Assert.AreEqual(0, changed.Count);
			Assert.AreEqual(0, t.CopiesChanges);

			// the value is stored all the same, so the next comparison is with it.
			Assert.IsFalse(t.SetTitle("Untitled"));
			Assert.IsTrue(t.SetTitle("Report"));
		}

		[TestMethod]
		public void FirstSetToAnythingElseIsAChange()
		{
			var t = new Form();
			var changed = new List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			Assert.IsTrue(t.SetTitle("Report"));
			t.Copies = 2;
			t.Limit = null;
			CollectionAssert.AreEquivalent(new[] { nameof(Form.Title), nameof(Form.Copies), nameof(Form.Limit), nameof(Form.Summary), nameof(Form.Summary) }, changed);
			Assert.IsNull(t.Limit);
		}

		[TestMethod]
		public void FirstSetOfAPrivatePropertyIsComparedToo()
		{
			var t = new Form();
			Assert.IsFalse(t.SetSecret("hidden"));
			Assert.IsTrue(t.SetSecret("known"));
		}

		[TestMethod]
		public void FirstSetOfANameThatIsNotAPropertyCountsAsAChange()
		{
			var t = new Form();
			Assert.IsTrue(t.SetUndeclared(null));
			Assert.IsFalse(t.SetUndeclared(null));

			var d = new DynamicViewModel();
			var changed = new List<string>();
			d.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
			d["Note"] = null;
			CollectionAssert.Contains(changed, "Note");
		}

		[TestMethod]
		public void FirstSetStillWorksWhenTheGetterCannotGiveADefault()
		{
			var t = new Form();
			t.Broken = 3;
			Assert.AreEqual(3, t.Broken);
		}

		[TestMethod]
		public void WhenByNameRunsWhenThePropertyChanges()
		{
			var t = new Form();
			t.Copies = 2;
			t.Copies = 2;
			t.Copies = 3;
			Assert.AreEqual(2, t.CopiesChanges);

			// other properties don't set it off.
			t.Paper = "A3";
			Assert.AreEqual(2, t.CopiesChanges);
		}

		[TestMethod]
		public void WhenByNamePassesTheNewValue()
		{
			var t = new Form();
			t.Title = "Report";
			t.Title = "Invoice";
			CollectionAssert.AreEqual(new[] { "Report", "Invoice" }, t.Titles);
		}

		[TestMethod]
		public void WhenByNameWatchesACalculatedMemberThatNobodyHasRead()
		{
			var t = new Form();
			t.Title = "Report";
			t.Copies = 2;
			CollectionAssert.AreEqual(new[] { "Report x1", "Report x2" }, t.Summaries);
		}

		[TestMethod]
		public void AMemberDefinedAfterItsWhenIsCalculatedStraightAway()
		{
			var t = new Form();
			t.WatchThenDefineLate();
			Assert.AreEqual(1, t.LateCalculations);

			t.Title = "Report";
			CollectionAssert.AreEqual(new[] { "late Untitled", "late Report" }, t.Lates);
		}

		[TestMethod]
		public void WhenByNameCanRunStraightAway()
		{
			var t = new Form();
			var seen = new List<string>();
			t.WatchTitleNow(seen);
			CollectionAssert.AreEqual(new[] { "Untitled" }, seen);

			t.Title = "Report";
			CollectionAssert.AreEqual(new[] { "Untitled", "Report" }, seen);
		}

		[TestMethod]
		public void WhenByNameStopsWhenDisposed()
		{
			var t = new Form();
			t.Paper = "A3";
			t.Stop.Dispose();
			t.Stop.Dispose();
			t.Paper = "A5";
			Assert.AreEqual(1, t.PaperChanges);

			// the others carry on until the view model is disposed.
			t.Copies = 2;
			Assert.AreEqual(1, t.CopiesChanges);
			t.Dispose();
			t.Copies = 3;
			Assert.AreEqual(1, t.CopiesChanges);
		}

		[TestMethod]
		public void WhenByNameRequiresANameAndAnAction()
		{
			var t = new Form();
			Assert.ThrowsException<ArgumentNullException>(() => t.WatchWithoutAnAction());
			Assert.ThrowsException<ArgumentNullException>(() => t.WatchWithoutAName());
		}
	}
}

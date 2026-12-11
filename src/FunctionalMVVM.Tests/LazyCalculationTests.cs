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
using System.Linq;

namespace FunctionalMVVM.Tests
{
	public class Row : BaseViewModel
	{
		public Row(Settings settings = null)
		{
			_settings = settings ?? new Settings();
			Compute(() => Label, () =>
			{
				LabelCalculations++;
				return Name + " #" + Number;
			});
			Compute(() => Shout, () =>
			{
				ShoutCalculations++;
				return Label.ToUpper();
			});
			Define(() => Theme, () => _settings.Theme);
			Compute(() => Border, () =>
			{
				BorderCalculations++;
				return Colour + " border";
			});
			Compute(() => Initial, () => Name.Length == 0 ? "" : Name.Substring(0, 1), value => Name = value + Name.Substring(Math.Min(1, Name.Length)));
		}

		public string Name { get => Get(""); set => Set(value); }
		public int Number { get => Get(0); set => Set(value); }
		public string Label => Get("");
		public string Shout => Get("");
		public string Theme => Get("");
		public string Border => Get("");
		public string Initial { get => Get(""); set => Set(value); }
		public string Late => Get("");

		// a plain field: nothing can tell that it changed.
		public string Colour = "red";

		// the trap: the 0 makes this Get<int>, though the property is a double.
		public double Price { get => Get(0); set => Set(value); }
		public DayOfWeek Day { get => Get(DayOfWeek.Monday); set => Set(value); }

		public int LabelCalculations;
		public int ShoutCalculations;
		public int BorderCalculations;
		public int LateCalculations;
		public readonly List<string> ValueChanges = new List<string>();

		public bool SetName(string value) => Set(value, nameof(Name));
		public bool SetInitial(string value) => Set(value, nameof(Initial));
		public void SetDayAsNumber(int value) => Set(value, nameof(Day));
		public void RecalculateBorder() => Recalculate(() => Border);
		public void RecalculateByName(string name) => Recalculate(name);
		public void DefineLate() => Compute(() => Late, () =>
		{
			LateCalculations++;
			return "late " + Name;
		});

		protected override void OnValueChanged(string memberName) => ValueChanges.Add(memberName);

		private readonly Settings _settings;
	}

	[TestClass]
	public class LazyCalculationTests
	{
		[TestMethod]
		public void ComputeIsNotRunUntilTheMemberIsRead()
		{
			var t = new Row() { Name = "Train", Number = 7 };
			Assert.AreEqual(0, t.LabelCalculations);

			Assert.AreEqual("Train #7", t.Label);
			Assert.AreEqual(1, t.LabelCalculations);

			// from then on it keeps up as before.
			t.Number = 8;
			Assert.AreEqual(2, t.LabelCalculations);
			Assert.AreEqual("Train #8", t.Label);
			Assert.AreEqual(2, t.LabelCalculations);
		}

		[TestMethod]
		public void DefineDoesNotListenUntilTheMemberIsRead()
		{
			var settings = new Settings();
			var t = new Row(settings);
			Assert.AreEqual(0, settings.SubscriberCount);

			Assert.AreEqual("light", t.Theme);
			Assert.AreEqual(1, settings.SubscriberCount);

			settings.Theme = "dark";
			settings.RaiseAllChanged();
			Assert.AreEqual("dark", t.Theme);
		}

		[TestMethod]
		public void ReadingAMemberCalculatesTheOnesItDependsOn()
		{
			var t = new Row() { Name = "Train", Number = 7 };
			Assert.AreEqual("TRAIN #7", t.Shout);
			Assert.AreEqual(1, t.LabelCalculations);
			Assert.AreEqual(1, t.ShoutCalculations);

			t.Name = "Tram";
			Assert.AreEqual("TRAM #7", t.Shout);
		}

		[TestMethod]
		public void ListeningToPropertyChangedCalculatesEverything()
		{
			var t = new Row() { Name = "Train", Number = 7 };
			var changed = new List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			// calculated, but the listener isn't told about the first values, just as when that happened in the constructor.
			Assert.AreEqual(1, t.LabelCalculations);
			Assert.AreEqual(1, t.ShoutCalculations);
			Assert.AreEqual(0, changed.Count);

			// members that were never read still report their changes.
			t.Number = 8;
			CollectionAssert.AreEquivalent(new[] { nameof(Row.Number), nameof(Row.Label), nameof(Row.Shout) }, changed);
		}

		[TestMethod]
		public void AMemberDefinedWhileListenedToIsCalculatedStraightAway()
		{
			var t = new Row() { Name = "Train" };
			var changed = new List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			t.DefineLate();
			Assert.AreEqual(1, t.LateCalculations);
			CollectionAssert.AreEqual(new[] { nameof(Row.Late) }, changed);
		}

		[TestMethod]
		public void AMemberDefinedLaterWithNobodyListeningWaitsToBeRead()
		{
			var t = new Row() { Name = "Train" };
			t.DefineLate();
			Assert.AreEqual(0, t.LateCalculations);
			Assert.AreEqual("late Train", t.Late);
		}

		[TestMethod]
		public void AWritableMemberCanBeAssignedBeforeItIsRead()
		{
			var t = new Row() { Name = "train" };
			t.Initial = "T";
			Assert.AreEqual("Train", t.Name);
			Assert.AreEqual("T", t.Initial);

			t.Name = "Bus";
			Assert.AreEqual("B", t.Initial);
		}

		[TestMethod]
		public void AMemberFirstReadAfterDisposeStillHasItsValue()
		{
			var t = new Row() { Name = "Train", Number = 7 };
			t.Dispose();
			Assert.AreEqual("Train #7", t.Label);

			// but it isn't kept up to date.
			t.Number = 8;
			Assert.AreEqual("Train #7", t.Label);
		}

		[TestMethod]
		public void DynamicPropertyNamesIncludeCalculatedPropertiesThatHaveNotBeenRead()
		{
			var t = new DynamicViewModel();
			t["Quantity"] = 2;
			t.ComputeProperty("Doubled", () => (int)t["Quantity"] * 2);
			CollectionAssert.AreEquivalent(new[] { "Quantity", "Doubled" }, t.GetPropertyNames().ToList());
			Assert.AreEqual(4, t["Doubled"]);
		}

		[TestMethod]
		public void SetReturnsWhetherTheValueChanged()
		{
			var t = new Row();
			// the first Set is compared with the getter's default.
			Assert.IsFalse(t.SetName(""));
			Assert.IsTrue(t.SetName("Train"));
			Assert.IsFalse(t.SetName("Train"));
		}

		[TestMethod]
		public void SetOnAWritableMemberReturnsWhetherItsValueChanged()
		{
			var t = new Row() { Name = "train" };
			Assert.AreEqual("t", t.Initial);
			Assert.IsTrue(t.SetInitial("T"));
			Assert.IsFalse(t.SetInitial("T"));
		}

		[TestMethod]
		public void OnValueChangedIsCalledForSetAndForRecalculatedMembers()
		{
			var t = new Row();
			Assert.AreEqual(" #0", t.Label);
			t.ValueChanges.Clear();

			t.Name = "Train";
			CollectionAssert.AreEquivalent(new[] { nameof(Row.Name), nameof(Row.Label) }, t.ValueChanges);

			// no change, no call.
			t.ValueChanges.Clear();
			t.Name = "Train";
			Assert.AreEqual(0, t.ValueChanges.Count);
		}

		[TestMethod]
		public void RecalculateRunsAComputeThatReadsSomethingUntracked()
		{
			var t = new Row();
			Assert.AreEqual("red border", t.Border);

			t.Colour = "blue";
			Assert.AreEqual("red border", t.Border);

			var changed = new List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
			t.RecalculateBorder();
			Assert.AreEqual("blue border", t.Border);
			CollectionAssert.AreEqual(new[] { nameof(Row.Border) }, changed);
		}

		[TestMethod]
		public void RecalculateLeavesAMemberThatHasNotBeenReadAlone()
		{
			var t = new Row();
			t.Colour = "blue";
			t.RecalculateBorder();
			Assert.AreEqual(0, t.BorderCalculations);
			Assert.AreEqual("blue border", t.Border);
		}

		[TestMethod]
		public void RecalculateIsHeldBackByDeferRecalculation()
		{
			var t = new Row();
			Assert.AreEqual("red border", t.Border);
			using (BaseViewModel.DeferRecalculation())
			{
				t.Colour = "blue";
				t.RecalculateBorder();
				t.RecalculateBorder();
				Assert.AreEqual("red border", t.Border);
			}
			Assert.AreEqual("blue border", t.Border);
			Assert.AreEqual(2, t.BorderCalculations);
		}

		[TestMethod]
		public void RecalculateRequiresACalculatedMember()
		{
			var t = new Row();
			Assert.ThrowsException<ArgumentException>(() => t.RecalculateByName(nameof(Row.Name)));
			Assert.ThrowsException<ArgumentNullException>(() => t.RecalculateByName(null));
		}

		[TestMethod]
		public void GetWithADefaultOfTheWrongTypeSaysWhatToDo()
		{
			var t = new Row();
			Assert.AreEqual(0.0, t.Price);
			t.Price = 2.5;

			var error = Assert.ThrowsException<InvalidCastException>(() => t.Price);
			StringAssert.Contains(error.Message, "'Price' holds a Double");
			StringAssert.Contains(error.Message, "Int32");
		}

		[TestMethod]
		public void AStoredNumberCanStillBeReadAsItsEnum()
		{
			var t = new Row();
			t.SetDayAsNumber(3);
			Assert.AreEqual(DayOfWeek.Wednesday, t.Day);
		}
	}
}

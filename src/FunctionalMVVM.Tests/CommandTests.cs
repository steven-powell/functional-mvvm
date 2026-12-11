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
using System.Windows.Input;

namespace FunctionalMVVM.Tests
{
	public class Editor : BaseViewModel
	{
		public Editor()
		{
			// a method can't be assigned to an ActionCommand directly: C# only applies the conversion to something that's already an Action.
			Save = new ActionCommand(DoSave, () => IsDirty);
			Clear = (Action)DoClear;
			Remove = new ActionCommand<int>(RemoveAt, index => index >= 0 && index < Lines.Count);
			Add = (Action<string>)Lines.Add;
		}

		public ActionCommand Save { get; }
		public ActionCommand Clear { get; }
		public ActionCommand<int> Remove { get; }
		public ActionCommand<string> Add { get; }

		// declared in one line: made on the first read and the same command from then on.
		public ActionCommand Undo => Command(DoUndo, () => Lines.Count < 3);
		public ActionCommand<string> Insert => Command<string>(Lines.Add);
		public ActionCommand<int> Keep => Command<int>(KeepOnly, count => count <= Lines.Count);

		public bool IsDirty { get => Get(false); set { if (Set(value)) Save.RaiseCanExecuteChanged(); } }
		public List<string> Lines { get; } = new List<string>() { "one", "two", "three" };
		public int Saves;

		private void DoUndo() => Lines.Add("undone");
		private void KeepOnly(int count) => Lines.RemoveRange(count, Lines.Count - count);
		private void DoSave() => Saves++;
		private void DoClear() => Lines.Clear();
		private void RemoveAt(int index) => Lines.RemoveAt(index);
	}

	[TestClass]
	public class CommandTests
	{
		[TestMethod]
		public void ActionCommandRunsItsAction()
		{
			var t = new Editor();
			t.Save.Execute();
			((ICommand)t.Save).Execute(null);
			((ICommand)t.Save).Execute("ignored");
			Assert.AreEqual(3, t.Saves);
		}

		[TestMethod]
		public void AnActionConvertsToAnActionCommand()
		{
			var t = new Editor();
			t.Clear.Execute();
			Assert.AreEqual(0, t.Lines.Count);

			Action nothing = null;
			ActionCommand command = nothing;
			Assert.IsNull(command);
		}

		[TestMethod]
		public void CommandWithoutCanExecuteCanAlwaysExecute()
		{
			var t = new Editor();
			Assert.IsTrue(t.Clear.CanExecute());
			Assert.IsTrue(((ICommand)t.Clear).CanExecute(null));
			Assert.IsTrue(((ICommand)t.Add).CanExecute("four"));
		}

		[TestMethod]
		public void CanExecuteAsksTheFunctionAndCanBeRaised()
		{
			var t = new Editor();
			var raised = 0;
			t.Save.CanExecuteChanged += (s, e) => raised++;
			Assert.IsFalse(t.Save.CanExecute());

			t.IsDirty = true;
			Assert.AreEqual(1, raised);
			Assert.IsTrue(((ICommand)t.Save).CanExecute(null));
		}

		[TestMethod]
		public void CommandRequiresAnAction()
		{
			Assert.ThrowsException<ArgumentNullException>(() => new ActionCommand(null));
			Assert.ThrowsException<ArgumentNullException>(() => new ActionCommand<int>(null));
		}

		[TestMethod]
		public void ParameterCommandPassesItsParameter()
		{
			var t = new Editor();
			t.Remove.Execute(0);
			((ICommand)t.Remove).Execute(0);
			CollectionAssert.AreEqual(new[] { "three" }, t.Lines);

			((ICommand)t.Add).Execute("four");
			CollectionAssert.AreEqual(new[] { "three", "four" }, t.Lines);
		}

		[TestMethod]
		public void ParameterCommandAsksCanExecuteWithTheParameter()
		{
			var t = new Editor();
			Assert.IsTrue(t.Remove.CanExecute(2));
			Assert.IsFalse(t.Remove.CanExecute(3));
			Assert.IsTrue(((ICommand)t.Remove).CanExecute(2));
			Assert.IsFalse(((ICommand)t.Remove).CanExecute(3));
		}

		[TestMethod]
		public void ParameterIsConvertedFromWhatXamlGives()
		{
			var t = new Editor();
			// CommandParameter="1" arrives as a string.
			((ICommand)t.Remove).Execute("1");
			CollectionAssert.AreEqual(new[] { "one", "three" }, t.Lines);

			var days = new List<DayOfWeek?>();
			ICommand pick = new ActionCommand<DayOfWeek?>(days.Add);
			pick.Execute("friday");
			pick.Execute(2);
			pick.Execute(null);
			CollectionAssert.AreEqual(new DayOfWeek?[] { DayOfWeek.Friday, DayOfWeek.Tuesday, null }, days);
		}

		[TestMethod]
		public void MissingParameterIsTheDefaultValue()
		{
			var t = new Editor();
			Assert.IsTrue(((ICommand)t.Remove).CanExecute(null));
			((ICommand)t.Remove).Execute(null);
			CollectionAssert.AreEqual(new[] { "two", "three" }, t.Lines);
		}

		[TestMethod]
		public void CommandMethodReturnsTheSameCommandEveryTime()
		{
			var t = new Editor();
			Assert.AreSame(t.Undo, t.Undo);
			Assert.AreSame(t.Insert, t.Insert);
			Assert.AreNotSame((object)t.Insert, t.Keep);
			Assert.AreNotSame(t.Undo, new Editor().Undo);
		}

		[TestMethod]
		public void CommandMethodRunsItsMethod()
		{
			var t = new Editor();
			Assert.IsFalse(t.Undo.CanExecute());
			t.Lines.RemoveAt(0);
			Assert.IsTrue(t.Undo.CanExecute());
			t.Undo.Execute();
			CollectionAssert.AreEqual(new[] { "two", "three", "undone" }, t.Lines);
		}

		[TestMethod]
		public void CommandMethodWithAParameterRunsItsMethod()
		{
			var t = new Editor();
			((ICommand)t.Insert).Execute("four");
			Assert.IsFalse(t.Keep.CanExecute(5));
			Assert.IsTrue(((ICommand)t.Keep).CanExecute("2"));
			((ICommand)t.Keep).Execute("2");
			CollectionAssert.AreEqual(new[] { "one", "two" }, t.Lines);
		}

		[TestMethod]
		public void ParameterThatCannotBeConvertedCannotExecute()
		{
			var t = new Editor();
			ICommand remove = t.Remove;
			Assert.IsFalse(remove.CanExecute("first"));
			Assert.IsFalse(remove.CanExecute(new object()));
			Assert.ThrowsException<ArgumentException>(() => remove.Execute("first"));
			Assert.AreEqual(3, t.Lines.Count);
		}
	}
}

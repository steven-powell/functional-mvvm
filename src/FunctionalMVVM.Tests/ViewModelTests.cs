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
using System.Linq.Expressions;
using FunctionalMVVM.Extensions;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace FunctionalMVVM.Tests
{
	public class Invoice : BaseViewModel
    {
		public int InvoiceNumber { get => Get(0); set => Set(value); }
		public double Total { get => Get(0.0); set => Set(value); }
		public bool IsPaid { get => Get(false); set => Set(value); }
    }
	public class Contact : BaseViewModel
	{
		public string FirstName { get => Get(""); set => Set(value); }
		public string LastName { get => Get(""); set => Set(value); }
		public string FullName => Get("");
		public string NationalPhoneNumber { get => Get(""); set => Set(value); }
		public int RegionCode { get => Get(1); set => Set(value); }
		public string PhoneNumber => Get("");
		public bool IsComplete => Get(false);
		public ObservableCollection<Invoice> Invoices => GetCollection<Invoice>();
		public bool IsCurrentCustomer => Get(false);
		public double AmountOwing => Get(0.0);

		public Contact()
		{
			Define(nameof(FullName), () => $"{FirstName} {LastName}");
			Define(nameof(PhoneNumber), () => RegionCode + "-" + NationalPhoneNumber);
			Define(nameof(IsComplete), () => !string.IsNullOrEmpty(LastName) && !string.IsNullOrEmpty(FirstName) && PhoneNumber.Length > 10);
			Define(nameof(IsCurrentCustomer), () => Invoices.Count > 0);
			Define(nameof(AmountOwing), () => Invoices.Where(inv => !inv.IsPaid).Sum(inv => inv.Total));

			Validate(nameof(NationalPhoneNumber), () =>
			{
				if (string.IsNullOrEmpty(NationalPhoneNumber))
					return "Phone number is required.";
				else if (NationalPhoneNumber.Length < 10)
					return "Phone number must be at least 10 digits.";
				return null;
			});
		}
	}

	public class Settings : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler PropertyChanged;
		public string Theme { get; set; } = "light";
		public void RaiseAllChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
		public int SubscriberCount => PropertyChanged?.GetInvocationList().Length ?? 0;
	}

	public class LineItem : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler PropertyChanged;
		public double Price
		{
			get => _price;
			set { _price = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Price))); }
		}
		public int SubscriberCount => PropertyChanged?.GetInvocationList().Length ?? 0;
		private double _price;
	}

	public class Basket : BaseViewModel
	{
		public Contact Customer { get => Get<Contact>(); set => Set(value); }
		public ObservableCollection<LineItem> Lines { get => GetCollection<LineItem>(); set => Set(value); }

		public string CustomerName => Get("");
		public double LinesTotal => Get(0.0);

		public Basket()
		{
			Define(() => CustomerName, () => Customer == null ? "nobody" : Customer.FullName);
			Define(() => LinesTotal, () => Lines.Sum(line => line.Price));
		}
	}

	public class Shipment : BaseViewModel
	{
		public static Settings Global { get; } = new Settings();

		public Basket Basket { get => Get<Basket>(); set => Set(value); }
		public object Owner { get => Get<object>(); set => Set(value); }

		public string Recipient => Get("");
		public string OwnerName => Get("");
		public double ExtrasTotal => Get(0.0);
		public string LocalTheme => Get("");
		public int LocalLineCount => Get(0);
		public string GlobalTheme => Get("");
		public string FirstExtraLabel => Get("");

		public readonly ObservableCollection<LineItem> Extras = new ObservableCollection<LineItem>();

		public Shipment(Settings settings, ObservableCollection<LineItem> lines)
		{
			// three levels deep.
			Define(() => Recipient, () => Basket == null || Basket.Customer == null ? "nobody" : Basket.Customer.FirstName);
			// through a cast.
			Define(() => OwnerName, () => Owner == null ? "nobody" : ((Contact)Owner).FirstName);
			// a collection held in a field.
			Define(() => ExtrasTotal, () => Extras.Sum(line => line.Price));
			// captured variables.
			Define(() => LocalTheme, () => settings.Theme);
			Define(() => LocalLineCount, () => lines.Count);
			// a static property.
			Define(() => GlobalTheme, () => Global.Theme);
			// through an indexer.
			Define(() => FirstExtraLabel, () => Extras.Count == 0 ? "none" : "$" + Extras[0].Price);
		}
	}

	public class Person : BaseViewModel
	{
		public string FirstName { get => Get(""); set => Set(value); }
		public string LastName { get => Get(""); set => Set(value); }
		public string FullName { get => Get(""); set => Set(value); }
		public ObservableCollection<Invoice> Invoices => GetCollection<Invoice>();
		public bool AllPaid { get => Get(false); set => Set(value); }

		public Person()
		{
			Define(() => FullName, () => (FirstName + " " + LastName).Trim(), value =>
			{
				var parts = (value ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
				// a name is required, so an empty one is refused.
				if (parts.Length == 0)
					return;
				FirstName = parts[0];
				LastName = string.Join(" ", parts.Skip(1));
			});

			Define(nameof(AllPaid), () => Invoices.Count > 0 && Invoices.All(inv => inv.IsPaid), value =>
			{
				foreach (var invoice in Invoices)
					invoice.IsPaid = value;
			});
		}

		public void DefineWithoutWriteBack() => Define(() => FullName, () => FirstName, null);
	}

	public class Counter : BaseViewModel
	{
		public int Count { get => Get(0); set => Set(value); }

		// expressions that only differ by a constant.
		public int PlusOne => Get(0);
		public int PlusTwo => Get(0);
		public double PositiveZero => Get(1.0);
		public double NegativeZero => Get(1.0);
		public string Scaled => Get("");

		public Counter(int scale)
		{
			Define(() => PlusOne, () => Count + 1);
			Define(() => PlusTwo, () => Count + 2);
			Define(() => PositiveZero, () => Count >= 0 ? 0.0 : 1.0);
			Define(() => NegativeZero, () => Count >= 0 ? -0.0 : 1.0);
			// a captured value that differs between instances.
			Define(() => Scaled, () => (Count * scale).ToString());
		}
	}

	public class Profile : DynamicViewModel
	{
		// a declared property alongside the dynamic ones.
		public int Age { get => Get(0); set => Set(value); }
		public string Summary => Get("");
		public string Describe() => "profile";

		public Profile()
		{
			// a declared, calculated property that reads a dynamic one.
			Define(() => Summary, () => this["Nickname"] + " (" + Age + ")");
		}
	}

	public class Account : BaseViewModel
	{
		public string Title { get => Get(""); set => Set(value); }
		public bool ShowDetails { get => Get(false); set => Set(value); }
		public string Details { get => Get(""); set => Set(value); }
		public Contact Owner { get => Get<Contact>(); set => Set(value); }
		public double Celsius { get => Get(0.0); set => Set(value); }
		public ObservableCollection<Invoice> Invoices => GetCollection<Invoice>();
		public ObservableCollection<LineItem> Lines => GetCollection<LineItem>();
		public ObservableCollection<Contact> Members => GetCollection<Contact>();
		public readonly Settings Settings = new Settings();

		public string Header => Get("");
		public string Status => Get("");
		public double LinesTotal => Get(0.0);
		public double MembersOwing => Get(0.0);
		public double Fahrenheit { get => Get(0.0); set => Set(value); }
		public string Theme => Get("");
		public string ThemeLabel => Get("");

		public int HeaderCalculations;
		public int StatusCalculations;

		public Account()
		{
			Compute(() => Header, () =>
			{
				HeaderCalculations++;
				var text = Title;
				if (ShowDetails)
					text += ": " + Details;

				// through a method.
				var owner = FindOwner();
				if (owner != null)
					text += " (" + owner.FirstName + ")";
				return text;
			});

			Compute(() => Status, () =>
			{
				StatusCalculations++;
				if (Invoices.Count == 0)
					return "No invoices";

				var unpaid = new System.Collections.Generic.List<Invoice>();
				foreach (var invoice in Invoices)
					if (!invoice.IsPaid)
						unpaid.Add(invoice);
				if (unpaid.Count == 0)
					return "Up to date";

				return unpaid.Count + " unpaid, " + unpaid.Sum(invoice => invoice.Total) + " owing";
			});

			// items that aren't view models.
			Compute(nameof(LinesTotal), () =>
			{
				var total = 0.0;
				foreach (var line in Lines)
					total += line.Price;
				return total;
			});

			// a calculated property of each item.
			Compute(() => MembersOwing, () =>
			{
				var total = 0.0;
				foreach (var member in Members)
					total += member.AmountOwing;
				return total;
			});

			Compute(() => Fahrenheit, () =>
			{
				var celsius = Celsius;
				return celsius * 9 / 5 + 32;
			},
			value => Celsius = (value - 32) * 5 / 9);

			// Settings doesn't use Get so a function can't see it being read. A Define can, and the function can read that.
			Define(() => Theme, () => Settings.Theme);
			Compute(() => ThemeLabel, () =>
			{
				var theme = Theme;
				return "Theme: " + theme;
			});
		}

		public void ComputeWithoutFunction() => Compute<string>(nameof(Header), null);
		private Contact FindOwner() => Owner;
	}

	public class Order : BaseViewModel
	{
		public static Invoice Shared = new Invoice();
		public readonly Settings Settings = new Settings();

		public int? Quantity { get => Get<int?>(5); set => Set(value); }
		public string Note { get => Get(""); set => Set(value); }
		public int Count { get => Get(0); set => Set(value); }
		private string Secret { get => Get("secret"); set => Set(value); }

		public double Weight => Get(0.0);
		public string Label => Get("unset");
		public string Shown => Get("");
		public double SharedTotal => Get(0.0);
		public string Theme => Get("");

		public Order()
		{
			Define(() => Weight, () => Count);
			Define(nameof(Label), () => MakeLabel());
			Define(() => Shown, () => Secret + "!");
			Define(() => SharedTotal, () => Shared.Total);
			Define(() => Theme, () => Settings.Theme);

			ValidateWhole(() => Count < 0 ? "Count cannot be negative." : null);
		}

		public void SetSecret(string secret) => Secret = secret;
		public void DefineWithoutProperty() => Define(() => MakeLabel(), () => "x");
		private string MakeLabel() => "label";
	}

	[TestClass]
	public class ViewModelTests
	{
		// FROM MASTER
		[TestMethod]
		public void DefinedPropertiesRecalculateWhenDependentPropertiesChange()
		{
			var t = new Contact();
			t.FirstName = "Albert";
			t.LastName = "Einstein";
			t.NationalPhoneNumber = "111-111-1111";
			t.RegionCode = 44;
			Assert.AreEqual("Albert Einstein", t.FullName);
			Assert.AreEqual("44-111-111-1111", t.PhoneNumber);
			Assert.IsTrue(t.IsComplete);

			t.FirstName = "A.";
			Assert.AreEqual("A. Einstein", t.FullName);
			t.RegionCode = 55;
			Assert.AreEqual("55-111-111-1111", t.PhoneNumber);
			t.NationalPhoneNumber = "0";
			Assert.IsFalse(t.IsComplete);			
		}

		[TestMethod]
		public void INotifyPropertyChangedEventTriggersUpdate()
        {
			var t = new Contact();
			Assert.IsFalse(t.IsCurrentCustomer);
			t.Invoices.Add(new Invoice()
			{
				InvoiceNumber = 1,
				Total = 100.0
			});
			Assert.IsTrue(t.IsCurrentCustomer);
		}

		[TestMethod]
		public void CollectionChangesTriggerRecalculation()
		{
			var t = new Contact();
			t.Invoices.Add(new Invoice()
			{
				InvoiceNumber = 1,
				Total = 100.0
			});
			Assert.AreEqual(100.0, t.AmountOwing);
			t.Invoices.Add(new Invoice()
			{
				InvoiceNumber = 1,
				Total = 300.0
			});
			Assert.AreEqual(400.0, t.AmountOwing);
			t.Invoices.RemoveAt(1);
			Assert.AreEqual(100.0, t.AmountOwing);
		}

		[TestMethod]
		public void RunsValidation()
        {
			var t = new Contact();
			t.NationalPhoneNumber = "Test";
			Assert.IsTrue(t.HasErrors);
			Assert.AreEqual("Phone number must be at least 10 digits.", t.GetErrors("NationalPhoneNumber").Cast<object>().FirstOrDefault());
			t.NationalPhoneNumber = "999-999-9999";
			Assert.IsFalse(t.HasErrors);
		}

		[TestMethod]
		public void ItemPropertyChangesTriggerRecalculation()
		{
			var t = new Contact();
			var invoice = new Invoice() { Total = 100.0 };
			t.Invoices.Add(invoice);
			Assert.AreEqual(100.0, t.AmountOwing);

			invoice.Total = 250.0;
			Assert.AreEqual(250.0, t.AmountOwing);
			invoice.IsPaid = true;
			Assert.AreEqual(0.0, t.AmountOwing);
		}

		[TestMethod]
		public void RemovedItemsAreNoLongerTracked()
		{
			var t = new Basket();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual(0.0, t.LinesTotal);
			var line = new LineItem() { Price = 10.0 };
			t.Lines.Add(line);
			Assert.AreEqual(1, line.SubscriberCount);

			t.Lines.Remove(line);
			Assert.AreEqual(0, line.SubscriberCount);
			Assert.AreEqual(0.0, t.LinesTotal);
		}

		[TestMethod]
		public void ReplacedCollectionIsTracked()
		{
			var t = new Basket();
			var oldLines = t.Lines;
			var oldLine = new LineItem() { Price = 1.0 };
			oldLines.Add(oldLine);

			var newLine = new LineItem() { Price = 10.0 };
			t.Lines = new ObservableCollection<LineItem>() { newLine };
			Assert.AreEqual(10.0, t.LinesTotal);

			t.Lines.Add(new LineItem() { Price = 5.0 });
			Assert.AreEqual(15.0, t.LinesTotal);
			newLine.Price = 20.0;
			Assert.AreEqual(25.0, t.LinesTotal);

			// the old collection and its items are let go.
			Assert.AreEqual(0, oldLine.SubscriberCount);
			oldLines.Add(new LineItem() { Price = 1000.0 });
			Assert.AreEqual(25.0, t.LinesTotal);
		}

		[TestMethod]
		public void ReplacedChildIsTracked()
		{
			var t = new Basket();
			Assert.AreEqual("nobody", t.CustomerName);

			var first = new Contact() { FirstName = "Albert", LastName = "Einstein" };
			t.Customer = first;
			Assert.AreEqual("Albert Einstein", t.CustomerName);
			first.FirstName = "A.";
			Assert.AreEqual("A. Einstein", t.CustomerName);

			var second = new Contact() { FirstName = "Marie", LastName = "Curie" };
			t.Customer = second;
			Assert.AreEqual("Marie Curie", t.CustomerName);
			second.FirstName = "M.";
			Assert.AreEqual("M. Curie", t.CustomerName);

			first.FirstName = "Bert";
			Assert.AreEqual("M. Curie", t.CustomerName);

			t.Customer = null;
			Assert.AreEqual("nobody", t.CustomerName);
		}

		[TestMethod]
		public void DisposeUnsubscribesFromItems()
		{
			var t = new Basket();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual(0.0, t.LinesTotal);
			var line = new LineItem() { Price = 10.0 };
			t.Lines.Add(line);

			t.Dispose();
			Assert.AreEqual(0, line.SubscriberCount);
			line.Price = 99.0;
			Assert.AreEqual(10.0, t.LinesTotal);
		}

		[TestMethod]
		public void DeeplyNestedPropertiesAreTracked()
		{
			var t = new Shipment(new Settings(), new ObservableCollection<LineItem>());
			Assert.AreEqual("nobody", t.Recipient);

			var customer = new Contact() { FirstName = "Albert" };
			t.Basket = new Basket() { Customer = customer };
			Assert.AreEqual("Albert", t.Recipient);

			// the deepest level.
			customer.FirstName = "Bert";
			Assert.AreEqual("Bert", t.Recipient);

			// the middle level.
			var replacement = new Contact() { FirstName = "Marie" };
			t.Basket.Customer = replacement;
			Assert.AreEqual("Marie", t.Recipient);
			replacement.FirstName = "M.";
			Assert.AreEqual("M.", t.Recipient);
			customer.FirstName = "ignored";
			Assert.AreEqual("M.", t.Recipient);

			// the top level.
			t.Basket = new Basket() { Customer = new Contact() { FirstName = "Niels" } };
			Assert.AreEqual("Niels", t.Recipient);
			replacement.FirstName = "ignored";
			Assert.AreEqual("Niels", t.Recipient);
		}

		[TestMethod]
		public void PropertiesReadThroughACastAreTracked()
		{
			var t = new Shipment(new Settings(), new ObservableCollection<LineItem>());
			var owner = new Contact() { FirstName = "Albert" };
			t.Owner = owner;
			Assert.AreEqual("Albert", t.OwnerName);
			owner.FirstName = "Bert";
			Assert.AreEqual("Bert", t.OwnerName);
		}

		[TestMethod]
		public void CollectionsHeldInFieldsAreTracked()
		{
			var t = new Shipment(new Settings(), new ObservableCollection<LineItem>());
			var line = new LineItem() { Price = 10.0 };
			t.Extras.Add(line);
			Assert.AreEqual(10.0, t.ExtrasTotal);
			line.Price = 15.0;
			Assert.AreEqual(15.0, t.ExtrasTotal);
			t.Extras.Clear();
			Assert.AreEqual(0.0, t.ExtrasTotal);
			Assert.AreEqual(0, line.SubscriberCount);
		}

		[TestMethod]
		public void CapturedVariablesAreTracked()
		{
			var settings = new Settings();
			var lines = new ObservableCollection<LineItem>();
			var t = new Shipment(settings, lines);
			Assert.AreEqual("light", t.LocalTheme);
			Assert.AreEqual(0, t.LocalLineCount);

			settings.Theme = "dark";
			settings.RaiseAllChanged();
			Assert.AreEqual("dark", t.LocalTheme);

			lines.Add(new LineItem());
			Assert.AreEqual(1, t.LocalLineCount);
		}

		[TestMethod]
		public void StaticPropertiesAreTracked()
		{
			Shipment.Global.Theme = "light";
			var t = new Shipment(new Settings(), new ObservableCollection<LineItem>());
			Assert.AreEqual("light", t.GlobalTheme);

			Shipment.Global.Theme = "dark";
			Shipment.Global.RaiseAllChanged();
			Assert.AreEqual("dark", t.GlobalTheme);

			t.Dispose();
			Shipment.Global.Theme = "light";
			Shipment.Global.RaiseAllChanged();
			Assert.AreEqual("dark", t.GlobalTheme);
		}

		[TestMethod]
		public void ItemsReadThroughAnIndexerAreTracked()
		{
			var t = new Shipment(new Settings(), new ObservableCollection<LineItem>());
			Assert.AreEqual("none", t.FirstExtraLabel);
			var line = new LineItem() { Price = 5.0 };
			t.Extras.Add(line);
			Assert.AreEqual("$5", t.FirstExtraLabel);
			line.Price = 7.0;
			Assert.AreEqual("$7", t.FirstExtraLabel);
		}

		[TestMethod]
		public void WritableDefineWritesBackToItsSources()
		{
			var t = new Person();
			t.FullName = "Marie Curie";
			Assert.AreEqual("Marie", t.FirstName);
			Assert.AreEqual("Curie", t.LastName);
			Assert.AreEqual("Marie Curie", t.FullName);
		}

		[TestMethod]
		public void WritableDefineStillRecalculatesFromItsSources()
		{
			var t = new Person();
			t.FullName = "Marie Curie";
			t.FirstName = "M.";
			Assert.AreEqual("M. Curie", t.FullName);
		}

		[TestMethod]
		public void WritableDefineNotifiesOnceWithTheFinalValue()
		{
			var t = new Person() { FirstName = "Albert", LastName = "Einstein" };
			var values = new System.Collections.Generic.List<string>();
			t.PropertyChanged += (s, e) =>
			{
				if (e.PropertyName == nameof(Person.FullName))
					values.Add(t.FullName);
			};

			t.FullName = "Marie Curie";
			CollectionAssert.AreEqual(new[] { "Marie Curie" }, values);
		}

		[TestMethod]
		public void WritableDefineKeepsTheCalculatedValueWhenItDiffersFromTheWrittenOne()
		{
			var t = new Person();
			t.FullName = "  Marie    Curie ";
			Assert.AreEqual("Marie Curie", t.FullName);
		}

		[TestMethod]
		public void WritableDefineNotifiesWhenAWriteIsRefused()
		{
			var t = new Person() { FirstName = "Albert", LastName = "Einstein" };
			var count = 0;
			t.PropertyChanged += (s, e) =>
			{
				if (e.PropertyName == nameof(Person.FullName))
					count++;
			};

			t.FullName = "";
			Assert.AreEqual("Albert Einstein", t.FullName);
			Assert.AreEqual(1, count);

			// writing the value it already has changes nothing and says nothing.
			t.FullName = "Albert Einstein";
			Assert.AreEqual(1, count);
		}

		[TestMethod]
		public void WritableDefineWritesBackToCollectionItems()
		{
			var t = new Person();
			var first = new Invoice();
			var second = new Invoice();
			t.Invoices.Add(first);
			t.Invoices.Add(second);
			Assert.IsFalse(t.AllPaid);

			var count = 0;
			t.PropertyChanged += (s, e) =>
			{
				if (e.PropertyName == nameof(Person.AllPaid))
					count++;
			};

			t.AllPaid = true;
			Assert.IsTrue(first.IsPaid);
			Assert.IsTrue(second.IsPaid);
			Assert.IsTrue(t.AllPaid);
			Assert.AreEqual(1, count);

			second.IsPaid = false;
			Assert.IsFalse(t.AllPaid);

			t.AllPaid = false;
			Assert.IsFalse(first.IsPaid);
		}

		[TestMethod]
		public void WritableDefineStillAcceptsWritesAfterDispose()
		{
			var t = new Person();
			t.Dispose();
			t.FullName = "Marie Curie";
			Assert.AreEqual("Marie", t.FirstName);
			Assert.AreEqual("Marie Curie", t.FullName);
		}

		[TestMethod]
		public void WritableDefineRequiresAWriteBackFunction()
		{
			var t = new Person();
			Assert.ThrowsException<ArgumentNullException>(() => t.DefineWithoutWriteBack());
		}

		[TestMethod]
		public void InstancesOfTheSameTypeAreIndependent()
		{
			var first = new Contact() { FirstName = "Albert", LastName = "Einstein" };
			var second = new Contact() { FirstName = "Marie", LastName = "Curie" };
			Assert.AreEqual("Albert Einstein", first.FullName);
			Assert.AreEqual("Marie Curie", second.FullName);

			second.FirstName = "M.";
			Assert.AreEqual("Albert Einstein", first.FullName);
			Assert.AreEqual("M. Curie", second.FullName);

			first.Invoices.Add(new Invoice() { Total = 5.0 });
			Assert.AreEqual(5.0, first.AmountOwing);
			Assert.AreEqual(0.0, second.AmountOwing);
		}

		[TestMethod]
		public void InstancesKeepTheirOwnCapturedVariables()
		{
			var firstSettings = new Settings();
			var secondSettings = new Settings();
			var first = new Shipment(firstSettings, new ObservableCollection<LineItem>());
			var second = new Shipment(secondSettings, new ObservableCollection<LineItem>());

			secondSettings.Theme = "dark";
			secondSettings.RaiseAllChanged();
			Assert.AreEqual("light", first.LocalTheme);
			Assert.AreEqual("dark", second.LocalTheme);

			var double_ = new Counter(2) { Count = 5 };
			var triple = new Counter(3) { Count = 5 };
			Assert.AreEqual("10", double_.Scaled);
			Assert.AreEqual("15", triple.Scaled);
		}

		[TestMethod]
		public void ExpressionsThatDifferByAConstantAreKeptApart()
		{
			var t = new Counter(1) { Count = 5 };
			Assert.AreEqual(6, t.PlusOne);
			Assert.AreEqual(7, t.PlusTwo);
			Assert.IsTrue(double.IsPositiveInfinity(1.0 / t.PositiveZero));
			Assert.IsTrue(double.IsNegativeInfinity(1.0 / t.NegativeZero));
		}

		[TestMethod]
		public void ReplacedItemsAreTracked()
		{
			var t = new Basket();
			var oldLine = new LineItem() { Price = 1.0 };
			var newLine = new LineItem() { Price = 2.0 };
			t.Lines.Add(oldLine);

			t.Lines[0] = newLine;
			Assert.AreEqual(2.0, t.LinesTotal);
			Assert.AreEqual(0, oldLine.SubscriberCount);

			newLine.Price = 3.0;
			Assert.AreEqual(3.0, t.LinesTotal);
		}

		[TestMethod]
		public void MovedItemsStayTracked()
		{
			var t = new Basket();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual(0.0, t.LinesTotal);
			var line = new LineItem() { Price = 1.0 };
			t.Lines.Add(line);
			t.Lines.Add(new LineItem() { Price = 2.0 });

			t.Lines.Move(0, 1);
			Assert.AreEqual(1, line.SubscriberCount);
			line.Price = 5.0;
			Assert.AreEqual(7.0, t.LinesTotal);
		}

		[TestMethod]
		public void AnItemInTheCollectionTwiceIsTrackedUntilBothAreRemoved()
		{
			var t = new Basket();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual(0.0, t.LinesTotal);
			var line = new LineItem() { Price = 1.0 };
			t.Lines.Add(line);
			t.Lines.Add(line);
			Assert.AreEqual(1, line.SubscriberCount);

			t.Lines.RemoveAt(0);
			line.Price = 4.0;
			Assert.AreEqual(4.0, t.LinesTotal);

			t.Lines.RemoveAt(0);
			Assert.AreEqual(0, line.SubscriberCount);
		}

		[TestMethod]
		public void DynamicPropertiesAreSetAndReadByName()
		{
			var t = new DynamicViewModel();
			Assert.IsNull(t["FirstName"]);

			var changed = new System.Collections.Generic.List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			t["FirstName"] = "Marie";
			Assert.AreEqual("Marie", t["FirstName"]);
			// the property's own name for {Binding FirstName}, the indexer's for {Binding [FirstName]}.
			CollectionAssert.AreEqual(new[] { "FirstName", "Item[]" }, changed);

			t["FirstName"] = "Marie";
			Assert.AreEqual(2, changed.Count);

			CollectionAssert.AreEqual(new[] { "FirstName" }, t.GetPropertyNames().ToList());
			Assert.ThrowsException<ArgumentException>(() => t[""] = 1);
		}

		[TestMethod]
		public void DynamicPropertiesAreMembersOfADynamic()
		{
			var t = new DynamicViewModel();
			dynamic d = t;
			Assert.IsNull(d.FirstName);

			var changed = new System.Collections.Generic.List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			d.FirstName = "Marie";
			d.Age = 66;
			Assert.AreEqual("Marie", d.FirstName);
			Assert.AreEqual(66, d.Age);
			Assert.AreEqual("Marie", t["FirstName"]);
			CollectionAssert.Contains(changed, "FirstName");
			CollectionAssert.Contains(changed, "Age");

			// an assignment gives back the value assigned.
			string assigned = d.LastName = "Curie";
			Assert.AreEqual("Curie", assigned);
		}

		[TestMethod]
		public void DeclaredMembersOfADynamicSubclassStillWork()
		{
			var t = new Profile();
			dynamic d = t;

			d.Age = 30;
			Assert.AreEqual(30, t.Age);
			Assert.AreEqual(30, d.Age);
			Assert.AreEqual("profile", d.Describe());

			// declared properties that use Get and Set share the same store, so they can be reached by name too.
			Assert.AreEqual(30, t["Age"]);
			t["Age"] = 31;
			Assert.AreEqual(31, t.Age);
		}

		[TestMethod]
		public void DefineTracksDynamicProperties()
		{
			var t = new Profile();
			t.Age = 30;
			t["Nickname"] = "Al";
			Assert.AreEqual("Al (30)", t.Summary);
			t["Nickname"] = "Bert";
			Assert.AreEqual("Bert (30)", t.Summary);
		}

		[TestMethod]
		public void DynamicPropertiesCanBeDefined()
		{
			var t = new DynamicViewModel();
			t["FirstName"] = "Marie";
			t["LastName"] = "Curie";
			t.DefineProperty("FullName", () => (string)t["FirstName"] + " " + (string)t["LastName"]);
			Assert.AreEqual("Marie Curie", t["FullName"]);

			var changed = new System.Collections.Generic.List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
			t["FirstName"] = "M.";
			Assert.AreEqual("M. Curie", t["FullName"]);
			CollectionAssert.Contains(changed, "FullName");

			dynamic d = t;
			Assert.AreEqual("M. Curie", d.FullName);
		}

		[TestMethod]
		public void DefineTracksDynamicPropertiesOfDynamicChildren()
		{
			var parent = new DynamicViewModel();
			var child = new DynamicViewModel();
			child["Name"] = "one";
			parent["Child"] = child;
			parent.DefineProperty("ChildName", () => parent["Child"] == null ? "none" : (string)((DynamicViewModel)parent["Child"])["Name"]);
			Assert.AreEqual("one", parent["ChildName"]);

			child["Name"] = "two";
			Assert.AreEqual("two", parent["ChildName"]);

			var replacement = new DynamicViewModel();
			replacement["Name"] = "three";
			parent["Child"] = replacement;
			Assert.AreEqual("three", parent["ChildName"]);

			parent["Child"] = null;
			Assert.AreEqual("none", parent["ChildName"]);
		}

		[TestMethod]
		public void DynamicPropertiesCanBeWritableDefinitions()
		{
			var t = new DynamicViewModel();
			t["Celsius"] = 100.0;
			t.DefineProperty("Fahrenheit", () => (double)t["Celsius"] * 9 / 5 + 32, value => t["Celsius"] = (value - 32) * 5 / 9);
			Assert.AreEqual(212.0, t["Fahrenheit"]);

			dynamic d = t;
			d.Fahrenheit = 32.0;
			Assert.AreEqual(0.0, t["Celsius"]);
			Assert.AreEqual(32.0, d.Fahrenheit);
		}

		[TestMethod]
		public void DynamicPropertiesCanBeValidated()
		{
			var t = new DynamicViewModel();
			t.ValidateProperty("Email", () => t["Email"] == null ? "Email is required." : null);
			Assert.IsTrue(t.HasErrors);
			Assert.AreEqual("Email is required.", t.GetErrors("Email").Cast<object>().Single());

			t["Email"] = "marie@example.com";
			Assert.IsFalse(t.HasErrors);
		}

		[TestMethod]
		public void ComputeRecalculatesWhenWhatTheFunctionReadChanges()
		{
			var t = new Account();
			Assert.AreEqual("", t.Header);

			t.Title = "Savings";
			Assert.AreEqual("Savings", t.Header);

			var changed = new System.Collections.Generic.List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
			t.Title = "Current";
			Assert.AreEqual("Current", t.Header);
			CollectionAssert.Contains(changed, nameof(Account.Header));
		}

		[TestMethod]
		public void ComputeOnlyTracksTheBranchThatRan()
		{
			var t = new Account() { Title = "Savings" };

			// Details isn't read while ShowDetails is false, so changing it doesn't run the function.
			var calculations = t.HeaderCalculations;
			t.Details = "joint";
			Assert.AreEqual(calculations, t.HeaderCalculations);
			Assert.AreEqual("Savings", t.Header);

			t.ShowDetails = true;
			Assert.AreEqual("Savings: joint", t.Header);
			t.Details = "single";
			Assert.AreEqual("Savings: single", t.Header);

			// and it stops being tracked when the branch stops being taken.
			t.ShowDetails = false;
			calculations = t.HeaderCalculations;
			t.Details = "ignored";
			Assert.AreEqual(calculations, t.HeaderCalculations);
			Assert.AreEqual("Savings", t.Header);
		}

		[TestMethod]
		public void ComputeTracksPropertiesReadThroughMethodsAndChildren()
		{
			var t = new Account() { Title = "Savings" };
			var owner = new Contact() { FirstName = "Marie" };
			t.Owner = owner;
			Assert.AreEqual("Savings (Marie)", t.Header);

			owner.FirstName = "M.";
			Assert.AreEqual("Savings (M.)", t.Header);

			var replacement = new Contact() { FirstName = "Irene" };
			t.Owner = replacement;
			Assert.AreEqual("Savings (Irene)", t.Header);

			// the old owner has been let go.
			var calculations = t.HeaderCalculations;
			owner.FirstName = "ignored";
			Assert.AreEqual(calculations, t.HeaderCalculations);
		}

		[TestMethod]
		public void ComputeTracksCollectionsAndTheItemPropertiesRead()
		{
			var t = new Account();
			Assert.AreEqual("No invoices", t.Status);

			var first = new Invoice() { Total = 100.0 };
			var second = new Invoice() { Total = 50.0 };
			t.Invoices.Add(first);
			t.Invoices.Add(second);
			Assert.AreEqual("2 unpaid, 150 owing", t.Status);

			second.Total = 75.0;
			Assert.AreEqual("2 unpaid, 175 owing", t.Status);
			first.IsPaid = true;
			Assert.AreEqual("1 unpaid, 75 owing", t.Status);

			// the function never reads InvoiceNumber, or the Total of a paid invoice.
			var calculations = t.StatusCalculations;
			second.InvoiceNumber = 7;
			first.Total = 999.0;
			Assert.AreEqual(calculations, t.StatusCalculations);

			second.IsPaid = true;
			Assert.AreEqual("Up to date", t.Status);
			t.Invoices.Clear();
			Assert.AreEqual("No invoices", t.Status);

			// removed items have been let go.
			calculations = t.StatusCalculations;
			second.IsPaid = false;
			Assert.AreEqual(calculations, t.StatusCalculations);
		}

		[TestMethod]
		public void ComputeTracksItemsThatAreNotViewModels()
		{
			var t = new Account();
			var line = new LineItem() { Price = 10.0 };
			t.Lines.Add(line);
			Assert.AreEqual(10.0, t.LinesTotal);
			line.Price = 15.0;
			Assert.AreEqual(15.0, t.LinesTotal);

			t.Lines.Remove(line);
			Assert.AreEqual(0.0, t.LinesTotal);
			Assert.AreEqual(0, line.SubscriberCount);
		}

		[TestMethod]
		public void ComputeTracksCalculatedPropertiesOfItems()
		{
			var t = new Account();
			var member = new Contact();
			t.Members.Add(member);
			var invoice = new Invoice() { Total = 40.0 };
			member.Invoices.Add(invoice);
			Assert.AreEqual(40.0, t.MembersOwing);

			invoice.IsPaid = true;
			Assert.AreEqual(0.0, t.MembersOwing);
		}

		[TestMethod]
		public void ComputeCanBeWritable()
		{
			var t = new Account() { Celsius = 100.0 };
			Assert.AreEqual(212.0, t.Fahrenheit);
			t.Fahrenheit = 32.0;
			Assert.AreEqual(0.0, t.Celsius);
			Assert.AreEqual(32.0, t.Fahrenheit);
		}

		[TestMethod]
		public void ComputeCanReadADefinedPropertyToReachObjectsItCannotSee()
		{
			var t = new Account();
			Assert.AreEqual("Theme: light", t.ThemeLabel);
			t.Settings.Theme = "dark";
			t.Settings.RaiseAllChanged();
			Assert.AreEqual("Theme: dark", t.ThemeLabel);
		}

		[TestMethod]
		public void ComputeStopsAfterDispose()
		{
			var t = new Account() { Title = "Savings" };
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual("Savings", t.Header);
			Assert.AreEqual("No invoices", t.Status);
			var invoice = new Invoice();
			t.Invoices.Add(invoice);
			t.Dispose();

			var calculations = t.HeaderCalculations + t.StatusCalculations;
			t.Title = "Current";
			invoice.IsPaid = true;
			t.Invoices.Add(new Invoice());
			Assert.AreEqual(calculations, t.HeaderCalculations + t.StatusCalculations);
			Assert.AreEqual("Savings", t.Header);
		}

		[TestMethod]
		public void ComputeRequiresAFunction()
		{
			var t = new Account();
			Assert.ThrowsException<ArgumentNullException>(() => t.ComputeWithoutFunction());
		}

		[TestMethod]
		public void ReadsInChangeHandlersAreNotRecordedAsDependencies()
		{
			var t = new DynamicViewModel();
			var other = new Contact();
			var calculations = 0;
			// a handler that reads another view model while the function below is part way through.
			t.PropertyChanged += (s, e) => { var ignored = other.FirstName; };
			t.ComputeProperty("Total", () =>
			{
				calculations++;
				t["Visits"] = calculations;
				return (int)(t["Base"] ?? 0) + 1;
			});

			var before = calculations;
			other.FirstName = "changed";
			Assert.AreEqual(before, calculations);

			t["Base"] = 10;
			Assert.AreEqual(11, t["Total"]);
		}

		[TestMethod]
		public void DynamicPropertiesCanBeComputedWithDynamicMembers()
		{
			var t = new DynamicViewModel();
			dynamic d = t;
			d.Quantity = 2;
			d.Price = 5.0;
			t.ComputeProperty("Summary", () =>
			{
				double total = d.Quantity * d.Price;
				if (total > 100)
					return "Large order: " + total;
				return "Order: " + total;
			});
			Assert.AreEqual("Order: 10", d.Summary);

			d.Quantity = 30;
			Assert.AreEqual("Large order: 150", d.Summary);
			t["Price"] = 1.0;
			Assert.AreEqual("Order: 30", d.Summary);
		}

		[TestMethod]
		public void DefineWithNoDependenciesSetsInitialValue()
		{
			var t = new Order();
			Assert.AreEqual("label", t.Label);
		}

		[TestMethod]
		public void TypedDefineConvertsToThePropertyType()
		{
			var t = new Order();
			t.Count = 3;
			Assert.AreEqual(3.0, t.Weight);
		}

		[TestMethod]
		public void TypedDefineRejectsNonPropertyExpression()
		{
			var t = new Order();
			Assert.ThrowsException<ArgumentException>(() => t.DefineWithoutProperty());
		}

		[TestMethod]
		public void DefineTracksPrivateProperties()
		{
			var t = new Order();
			Assert.AreEqual("secret!", t.Shown);
			t.SetSecret("hidden");
			Assert.AreEqual("hidden!", t.Shown);
		}

		[TestMethod]
		public void DefineTracksStaticFields()
		{
			var t = new Order();
			Order.Shared.Total = 42.0;
			Assert.AreEqual(42.0, t.SharedTotal);
			t.Dispose();
		}

		[TestMethod]
		public void EmptyPropertyNameTriggersRecalculation()
		{
			var t = new Order();
			Assert.AreEqual("light", t.Theme);
			t.Settings.Theme = "dark";
			t.Settings.RaiseAllChanged();
			Assert.AreEqual("dark", t.Theme);
		}

		[TestMethod]
		public void DisposeStopsRecalculation()
		{
			var t = new Order();
			// a calculated member isn't calculated, and doesn't listen to anything, until it's first read.
			Assert.AreEqual("light", t.Theme);
			t.Dispose();
			t.Settings.Theme = "dark";
			t.Settings.RaiseAllChanged();
			Assert.AreEqual("light", t.Theme);
		}

		[TestMethod]
		public void SettingNullOverNonNullDefaultNotifies()
		{
			var t = new Order();
			var changed = new System.Collections.Generic.List<string>();
			t.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

			t.Quantity = null;
			Assert.IsNull(t.Quantity);
			t.Note = null;
			Assert.IsNull(t.Note);

			CollectionAssert.AreEqual(new[] { nameof(Order.Quantity), nameof(Order.Note) }, changed);
		}

		[TestMethod]
		public void SettingTheSameValueDoesNotNotifyAgain()
		{
			var t = new Order();
			t.Note = "a";
			var count = 0;
			t.PropertyChanged += (s, e) => count++;

			t.Note = "a";
			Assert.AreEqual(0, count);
			t.Note = "b";
			Assert.AreEqual(1, count);
		}

		[TestMethod]
		public void InitialStateIsValidated()
		{
			var t = new Contact();
			Assert.IsTrue(t.HasErrors);
			Assert.AreEqual("Phone number is required.", t.GetErrors(nameof(Contact.NationalPhoneNumber)).Cast<object>().Single());
		}

		[TestMethod]
		public void ErrorsChangedIsRaisedWhenErrorsAppearAndClear()
		{
			var t = new Contact();
			t.NationalPhoneNumber = "999-999-9999";
			var raised = new System.Collections.Generic.List<string>();
			t.ErrorsChanged += (s, e) => raised.Add(e.PropertyName);

			t.NationalPhoneNumber = "888-888-8888";
			Assert.AreEqual(0, raised.Count);

			t.NationalPhoneNumber = "1";
			CollectionAssert.AreEqual(new[] { nameof(Contact.NationalPhoneNumber) }, raised);

			t.NationalPhoneNumber = "999-999-9999";
			Assert.AreEqual(2, raised.Count);
			Assert.IsFalse(t.HasErrors);
		}

		[TestMethod]
		public void ValidationRunsBeforePropertyChanged()
		{
			var t = new Contact();
			t.NationalPhoneNumber = "999-999-9999";
			bool? hadErrorsDuringNotification = null;
			t.PropertyChanged += (s, e) =>
			{
				if (e.PropertyName == nameof(Contact.NationalPhoneNumber))
					hadErrorsDuringNotification = t.HasErrors;
			};

			t.NationalPhoneNumber = "1";
			Assert.AreEqual(true, hadErrorsDuringNotification);
		}

		[TestMethod]
		public void GetErrorsTreatsNullAndEmptyAsWholeObjectErrors()
		{
			var t = new Order();
			Assert.IsFalse(t.GetErrors(null).Cast<object>().Any());

			t.Count = -1;
			Assert.IsTrue(t.HasErrors);
			Assert.AreEqual("Count cannot be negative.", t.GetErrors(null).Cast<object>().Single());
			Assert.AreEqual("Count cannot be negative.", t.GetErrors(string.Empty).Cast<object>().Single());

			t.Count = 1;
			Assert.IsFalse(t.HasErrors);
		}
	}
}

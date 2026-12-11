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
using System.ComponentModel;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Running;

namespace FunctionalMVVM.Benchmarks
{
	/// <summary>
	/// Compares view models built on BaseViewModel (Library) with the same view models written by hand (Manual).
	/// Each category is one operation; Ratio is the library's cost relative to the hand written version.
	/// Every view model has one PropertyChanged subscriber, standing in for a bound view.
	/// </summary>
	[MemoryDiagnoser]
	[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
	[CategoriesColumn]
	public class ViewModelBenchmarks
	{
		/// <summary>Number of invoices in the collection for the collection benchmarks.</summary>
		[Params(10, 1000)]
		public int InvoiceCount;

		private ManualContact _manual;
		private LibraryContact _library;
		private ManualInvoice _manualInvoice;
		private LibraryInvoice _libraryInvoice;
		private ManualInvoice _manualExtra;
		private LibraryInvoice _libraryExtra;
		private int _notifications;
		private bool _flip;

		[GlobalSetup]
		public void Setup()
		{
			PropertyChangedEventHandler view = (s, e) => _notifications++;

			_manual = new ManualContact() { FirstName = "Albert", LastName = "Einstein", Age = 40 };
			_library = new LibraryContact() { FirstName = "Albert", LastName = "Einstein", Age = 40 };
			for (var i = 0; i < InvoiceCount; i++)
			{
				_manual.Invoices.Add(new ManualInvoice() { Total = 10.0 });
				_library.Invoices.Add(new LibraryInvoice() { Total = 10.0 });
			}
			_manualInvoice = _manual.Invoices[0];
			_libraryInvoice = _library.Invoices[0];
			_manualExtra = new ManualInvoice() { Total = 10.0 };
			_libraryExtra = new LibraryInvoice() { Total = 10.0 };

			_manual.PropertyChanged += view;
			_library.PropertyChanged += view;
		}

		[GlobalCleanup]
		public void Cleanup() => _library.Dispose();

		// Reading a stored property.

		[Benchmark(Baseline = true), BenchmarkCategory("Get string")]
		public string GetString_Manual() => _manual.Notes;

		[Benchmark, BenchmarkCategory("Get string")]
		public string GetString_Library() => _library.Notes;

		[Benchmark(Baseline = true), BenchmarkCategory("Get int")]
		public int GetInt_Manual() => _manual.Age;

		[Benchmark, BenchmarkCategory("Get int")]
		public int GetInt_Library() => _library.Age;

		// Reading a calculated property. By hand it's calculated on every read; the library stores the result.

		[Benchmark(Baseline = true), BenchmarkCategory("Get calculated")]
		public string GetCalculated_Manual() => _manual.FullName;

		[Benchmark, BenchmarkCategory("Get calculated")]
		public string GetCalculated_Library() => _library.FullName;

		// Setting a property nothing depends on. The value alternates so every set is a change and notifies.

		[Benchmark(Baseline = true), BenchmarkCategory("Set string")]
		public void SetString_Manual() => _manual.Notes = (_flip = !_flip) ? "a" : "b";

		[Benchmark, BenchmarkCategory("Set string")]
		public void SetString_Library() => _library.Notes = (_flip = !_flip) ? "a" : "b";

		[Benchmark(Baseline = true), BenchmarkCategory("Set int")]
		public void SetInt_Manual() => _manual.Age = (_flip = !_flip) ? 40 : 41;

		[Benchmark, BenchmarkCategory("Set int")]
		public void SetInt_Library() => _library.Age = (_flip = !_flip) ? 40 : 41;

		// Setting a property to the value it already has.

		[Benchmark(Baseline = true), BenchmarkCategory("Set unchanged")]
		public void SetUnchanged_Manual() => _manual.Notes = "same";

		[Benchmark, BenchmarkCategory("Set unchanged")]
		public void SetUnchanged_Library() => _library.Notes = "same";

		// Setting a property a calculated property depends on, then reading the calculated property as a view would.

		[Benchmark(Baseline = true), BenchmarkCategory("Set + calculated")]
		public string SetWithDependent_Manual()
		{
			_manual.FirstName = (_flip = !_flip) ? "Albert" : "Bert";
			return _manual.FullName;
		}

		[Benchmark, BenchmarkCategory("Set + calculated")]
		public string SetWithDependent_Library()
		{
			_library.FirstName = (_flip = !_flip) ? "Albert" : "Bert";
			return _library.FullName;
		}

		// Changing one item in the collection, then reading the total calculated over the collection.

		[Benchmark(Baseline = true), BenchmarkCategory("Item change")]
		public double ItemChange_Manual()
		{
			_manualInvoice.IsPaid = !_manualInvoice.IsPaid;
			return _manual.AmountOwing;
		}

		[Benchmark, BenchmarkCategory("Item change")]
		public double ItemChange_Library()
		{
			_libraryInvoice.IsPaid = !_libraryInvoice.IsPaid;
			return _library.AmountOwing;
		}

		// Adding and removing an item, reading the total after each.

		[Benchmark(Baseline = true), BenchmarkCategory("Add + remove")]
		public double AddRemove_Manual()
		{
			_manual.Invoices.Add(_manualExtra);
			var total = _manual.AmountOwing;
			_manual.Invoices.RemoveAt(_manual.Invoices.Count - 1);
			return total + _manual.AmountOwing;
		}

		[Benchmark, BenchmarkCategory("Add + remove")]
		public double AddRemove_Library()
		{
			_library.Invoices.Add(_libraryExtra);
			var total = _library.AmountOwing;
			_library.Invoices.RemoveAt(_library.Invoices.Count - 1);
			return total + _library.AmountOwing;
		}

		// Creating an empty view model. For the library this includes compiling the Define expressions.

		[Benchmark(Baseline = true), BenchmarkCategory("Construct")]
		public object Construct_Manual() => new ManualContact();

		[Benchmark, BenchmarkCategory("Construct")]
		public object Construct_Library() => new LibraryContact();
	}

	public static class Program
	{
		public static void Main(string[] args)
			=> BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
	}
}

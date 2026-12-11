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
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace FunctionalMVVM.Benchmarks
{
	// The same two view models written twice: once on BaseViewModel and once by hand with backing fields.

	public class LibraryInvoice : BaseViewModel
	{
		public double Total { get => Get(0.0); set => Set(value); }
		public bool IsPaid { get => Get(false); set => Set(value); }
	}

	public class LibraryContact : BaseViewModel
	{
		public string FirstName { get => Get(""); set => Set(value); }
		public string LastName { get => Get(""); set => Set(value); }
		public string Notes { get => Get(""); set => Set(value); }
		public int Age { get => Get(0); set => Set(value); }
		public string FullName => Get("");
		public ObservableCollection<LibraryInvoice> Invoices => GetCollection<LibraryInvoice>();
		public double AmountOwing => Get(0.0);

		public LibraryContact()
		{
			Define(() => FullName, () => FirstName + " " + LastName);
			Define(() => AmountOwing, () => Invoices.Where(inv => !inv.IsPaid).Sum(inv => inv.Total));
		}
	}

	public abstract class ManualViewModel : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler PropertyChanged;

		protected void RaisePropertyChanged([CallerMemberName] string memberName = null)
			=> PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(memberName));
	}

	public class ManualInvoice : ManualViewModel
	{
		public double Total
		{
			get => _total;
			set { if (_total == value) return; _total = value; RaisePropertyChanged(); }
		}
		public bool IsPaid
		{
			get => _isPaid;
			set { if (_isPaid == value) return; _isPaid = value; RaisePropertyChanged(); }
		}

		private double _total;
		private bool _isPaid;
	}

	public class ManualContact : ManualViewModel
	{
		public string FirstName
		{
			get => _firstName;
			set { if (_firstName == value) return; _firstName = value; RaisePropertyChanged(); RaisePropertyChanged(nameof(FullName)); }
		}
		public string LastName
		{
			get => _lastName;
			set { if (_lastName == value) return; _lastName = value; RaisePropertyChanged(); RaisePropertyChanged(nameof(FullName)); }
		}
		public string Notes
		{
			get => _notes;
			set { if (_notes == value) return; _notes = value; RaisePropertyChanged(); }
		}
		public int Age
		{
			get => _age;
			set { if (_age == value) return; _age = value; RaisePropertyChanged(); }
		}
		public string FullName => FirstName + " " + LastName;
		public ObservableCollection<ManualInvoice> Invoices { get; } = new ObservableCollection<ManualInvoice>();
		public double AmountOwing => Invoices.Where(inv => !inv.IsPaid).Sum(inv => inv.Total);

		public ManualContact()
		{
			Invoices.CollectionChanged += OnInvoicesChanged;
		}

		private void OnInvoicesChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (e.OldItems != null)
				foreach (ManualInvoice invoice in e.OldItems)
					invoice.PropertyChanged -= OnInvoiceChanged;
			if (e.NewItems != null)
				foreach (ManualInvoice invoice in e.NewItems)
					invoice.PropertyChanged += OnInvoiceChanged;
			RaisePropertyChanged(nameof(AmountOwing));
		}

		private void OnInvoiceChanged(object sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(ManualInvoice.IsPaid) || e.PropertyName == nameof(ManualInvoice.Total))
				RaisePropertyChanged(nameof(AmountOwing));
		}

		private string _firstName = "";
		private string _lastName = "";
		private string _notes = "";
		private int _age;
	}
}

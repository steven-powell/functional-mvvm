# functional-mvvm
Components to make MVVM more concise, easy and testable.

## Name members with nameof
Define, Compute and When each take the member they're about either by name, `nameof(FullName)`, or as an expression, `() => FullName`. Prefer the name. C# builds the expression again every time the line runs, which makes the expression forms several times slower to set up, and in a view model with hundreds of members or a list of thousands of rows that's the difference you notice. The expression forms are there for when the compile time checking described under "Type-checked definitions" is worth more than the speed.

## Example
```cs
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
	}
}
```
In the example above any changes to properties with setters will trigger PropertyChanged events. The properties with getters only are calculated values. For instance FullName is defined as $"{FirstName} {LastName}". Any changes to FirstName or LastName will recalculate FullName and also trigger a PropertyChanged event for FullName.

If an object that implements INotifyCollectionChanged is refered to in a Define expression then any changes to the collection content will trigger the expresion to be recalculated. That covers adding, removing and replacing items, and a change to any property of an item that implements INotifyPropertyChanged. In the example, marking an invoice as paid recalculates AmountOwing.

Dependencies are worked out again after every recalculation, so replacing a child object or a collection that an expression reads moves the tracking over to the new one.

BaseViewModel implements IDisposable so that when it's disposed all event handlers are cleaned up.

## Type-checked definitions
Define can also take the property as an expression instead of a name. The compiler then checks that the calculation returns the property's type and applies any implicit conversion:
```cs
Define(() => AmountOwing, () => Invoices.Where(inv => !inv.IsPaid).Sum(inv => inv.Total));
```
With the `nameof` form the calculation must return exactly the property's type, or reading the property throws an InvalidCastException.

## Writable definitions
A calculated property can also be assigned to. Give the property a normal setter and pass Define a third function that writes a new value back to the properties the calculation reads:
```cs
public string FullName { get => Get(""); set => Set(value); }

public Contact()
{
	Define(() => FullName, () => (FirstName + " " + LastName).Trim(), value =>
	{
		var parts = (value ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length == 0)
			return;
		FirstName = parts[0];
		LastName = string.Join(" ", parts.Skip(1));
	});
}
```
Setting FullName to "Marie Curie" sets FirstName and LastName. FullName is then recalculated once, so it always holds what the calculation returns and not necessarily what was assigned: assigning "  Marie   Curie " leaves it as "Marie Curie". PropertyChanged is raised once for FullName, with the final value, and it's also raised when the write back function refuses the value so that a bound control goes back to showing the real one.

The same works over a collection, for a "select all" check box say:
```cs
Define(() => AllPaid, () => Invoices.Count > 0 && Invoices.All(inv => inv.IsPaid), value =>
{
	foreach (var invoice in Invoices)
		invoice.IsPaid = value;
});
```

## Functions with more than one statement
A Define calculation has to be a single expression, because that's all C# can hand over in a form that can be searched for properties. C# also keeps some of its newer syntax out of such expressions: `switch`, `is` patterns and `?.` won't compile inside a Define. Compute takes an ordinary function instead, with as many statements as it needs:
```cs
public string Status => Get("");

public Contact()
{
	Compute(() => Status, () =>
	{
		if (Invoices.Count == 0)
			return "No invoices";

		var unpaid = Invoices.Where(inv => !inv.IsPaid).ToList();
		if (unpaid.Count == 0)
			return "Up to date";

		return $"{unpaid.Count} unpaid, {unpaid.Sum(inv => inv.Total)} owing";
	});
}
```
Compute finds what the function depends on by running it: every property read through Get while it runs is recorded, on this view model or any other, and a change to one of them runs the function again. That makes it different from Define in a few ways:
- Anything goes in the function: loops, local variables, calls to other methods.
- Only what was actually read is tracked. Above, the Total of a paid invoice is never read, so changing it doesn't recalculate Status. The same goes for a branch that wasn't taken.
- Only properties that use Get are seen. A class that implements INotifyPropertyChanged with its own backing fields is invisible to Compute, where Define can track it. To depend on one, Define a property from it and read that property in the function.
- A collection is tracked when it comes from GetCollection or Get. Items that aren't a BaseViewModel are tracked as a whole, as Define does.

Compute has the same forms as Define: the member by name or as an expression, and a third function to make it writable. It has its own name because C# can't choose between a function and an expression when both are offered for the same lambda.

## When calculations run
A Define or Compute member isn't calculated in the constructor. It's calculated the first time its value is needed, which is the first of:
- the member being read, by a binding or by code, including another calculation that uses it
- a writable member being assigned to
- something subscribing to the view model's PropertyChanged event

Until then it costs very little and listens to nothing, so a list of a thousand rows with ten calculated texts each only pays for the rows that are shown. Once it has been calculated it's kept up to date as its sources change.

Subscribing to PropertyChanged calculates every member that's still waiting, so a listener is told about changes to members nobody has read. They're calculated before the handler is added, so it isn't sent their first values. On a view model that's already listened to, a new Define or Compute is calculated straight away.

A calculation that reads something which can't be tracked, a field or an object that doesn't raise PropertyChanged, can be run again by hand:
```cs
public string Border => Get("");

public TrainRow(Train train)
{
	Compute(() => Border, () => train.Colour + " border");
}

public void TrainColourChanged() => Recalculate(() => Border);
```
Recalculate takes the member as an expression or by name, is held back by DeferRecalculation like any other recalculation, and does nothing for a member that hasn't been calculated yet, since it will read the latest values when it is.

## Reacting to changes
Define and Compute produce a value. When runs an action instead, each time the value of an expression changes:
```cs
public Customer SelectedCustomer { get => Get<Customer>(); set => Set(value); }

public OrdersViewModel()
{
	When(() => SelectedCustomer, customer => LoadOrders(customer));
}
```
The expression is tracked the way a Define expression is, and the action is passed the new value. It only runs when the value is different from last time, and not when the view model is created unless `runNow: true` is added. When returns an object to dispose to stop it early; disposing the view model stops it too.

When the thing to react to is a single property of the view model itself, name it instead:
```cs
When(nameof(SelectedCustomer), () => LoadOrders(SelectedCustomer));
When<Customer>(nameof(SelectedCustomer), customer => LoadOrders(customer));
```
This form builds and tracks nothing: the action is called when that property's value changes, whether it was Set or recalculated. It costs next to nothing to set up, so a view model can have hundreds of them. The second line is passed the new value, and has to be given the property's type. Unlike the expression form it isn't held back by DeferRecalculation.

## Acting on a change
Set returns true when the value changed, which is when PropertyChanged is raised:
```cs
public string Search
{
	get => Get("");
	set { if (Set(value)) Refresh(); }
}
```
The first Set of a property is compared with the default its getter had been returning, so setting a property to the value it already shows isn't a change, the first time or any other. Set finds that default by reading the property, which is why a property's getter shouldn't do anything but call Get.

To act on changes to any member, override OnValueChanged. It's called after PropertyChanged has been raised for a member that was Set or recalculated:
```cs
protected override void OnValueChanged(string memberName)
{
	if (memberName != nameof(IsDirty))
		IsDirty = true;
}
```
A subclass of DynamicViewModel should call the base method, which is what keeps indexer bindings up to date.

## Batches of changes
A calculated property is recalculated every time something it depends on changes, so setting a property on each of 500 items recalculates their total 500 times. DeferRecalculation holds that back until the batch is done:
```cs
using (BaseViewModel.DeferRecalculation())
{
	foreach (var invoice in Invoices)
		invoice.IsPaid = true;
}
```
Everything that was affected, Define, Compute and When, runs once when the `using` block ends. Inside the block calculated properties keep the value they had before it; one that's read for the first time inside the block is calculated there and then. PropertyChanged for the properties being set is still raised as each one is set. It applies to the thread it's called on.

## Threads
A view model belongs to the thread it's created on. When that thread has a SynchronizationContext, which a WPF user interface thread does, a Set made on any other thread is carried out on the owning thread, and so are the validation, recalculation and events that follow from it. Set returns once that's done:
```cs
await Task.Run(() =>
{
	var total = CalculateSlowly();
	Total = total;	// no Dispatcher call needed
});
```
Things to know:
- The calling thread waits for the owning thread. If the owning thread is itself blocked waiting for that work, with `Task.Wait()` or `.Result`, the two will wait for each other forever.
- Only Set is brought across. Reading properties from another thread while the owning thread is changing them isn't safe, and neither is changing an ObservableCollection, which WPF requires to happen on the user interface thread.
- A view model created on a thread without a SynchronizationContext, a thread pool thread or a unit test for instance, behaves as it always did.

## Lifetime
A view model listens to the objects its calculations depend on, but those objects don't keep it alive: it can be garbage collected as soon as nothing else refers to it, even if it depends on something that lives for the whole application. Calling Dispose is still the way to make it stop straight away, and is worth doing when a When has side effects that shouldn't carry on until the next garbage collection. After Dispose calculated members keep the values they had. One that had never been read is calculated when it first is, and stays at that.

## Dynamic view models
DynamicViewModel is a BaseViewModel whose properties don't have to be declared, like ExpandoObject. A property comes into being when it's first set, by name or as a member of a `dynamic`. A property that hasn't been set reads as null.
```cs
var vm = new DynamicViewModel();
vm["FirstName"] = "Marie";

dynamic d = vm;
d.LastName = "Curie";
```
In WPF these bind like any other property, `{Binding FirstName}`, or through the indexer, `{Binding [FirstName]}`. The first form is updated only when that property changes; the indexer form is updated when any property of the object changes.

Calculated properties and validation are added by name. C# doesn't allow `dynamic` inside an expression, so a calculation reads the properties through the indexer. They're tracked when the name is a constant:
```cs
vm.DefineProperty("FullName", () => (string)vm["FirstName"] + " " + (string)vm["LastName"]);
vm.ValidateProperty("FirstName", () => string.IsNullOrEmpty((string)vm["FirstName"]) ? "First name is required." : null);
```
ComputeProperty is the Compute equivalent, and since its function is ordinary code it can read the properties as members of a `dynamic`:
```cs
vm.ComputeProperty("Summary", () =>
{
	double total = d.Quantity * d.Price;
	return total > 100 ? "Large order: " + total : "Order: " + total;
});
```
DynamicViewModel can also be used as a base class. Properties declared on the subclass work as normal, and the ones that use Get and Set can be reached by name as well.

There's no compile time checking of names: setting a mistyped name creates a new property.

## Commands
ActionCommand is an ICommand that runs a method, and ActionCommand<T> one that passes the command's parameter to it. The Command method declares one in a line:
```cs
public ActionCommand Save => Command(DoSave, () => IsDirty);
public ActionCommand<int> Remove => Command<int>(RemoveAt);

public bool IsDirty { get => Get(false); set { if (Set(value)) Save.RaiseCanExecuteChanged(); } }
```
The command is made the first time the property is read and the same one is returned from then on. The second argument is optional and says whether the command can be used at the moment; call RaiseCanExecuteChanged when its answer changes. For a method that takes a parameter the type has to be given, `Command<int>`, since C# can't work it out from a method name.

The classes can be used on their own as well, `Save = new ActionCommand(DoSave);`. An Action converts to an ActionCommand implicitly, and an Action<T> to an ActionCommand<T>, but only a value that's already an Action: C# won't apply the conversion to a method name or a lambda, so `ActionCommand Save = DoSave;` doesn't compile.

An ActionCommand<T> converts the parameter it's given when it isn't a T already, so `CommandParameter="5"` in XAML, which arrives as a string, works for an ActionCommand<int>. No parameter at all is passed on as the default value of T. A parameter that can't be converted makes CanExecute false.

### Async commands
Give Command a method that returns a Task and it makes an AsyncCommand, or an AsyncCommand<T> for one that takes the parameter:
```cs
public AsyncCommand Download => Command(DownloadAsync, () => IsOnline);
public AsyncCommand<string> Open => Command<string>(OpenAsync);
public AsyncCommand Stop => Command(StopAsync, allowConcurrent: true);
```
While a run is still going the command can't be used, so a button bound to it is disabled and a second press doesn't start the work twice. `allowConcurrent: true` turns that off, for a command like Stop that has to stay pressable. IsRunning is true during a run and raises PropertyChanged, so a progress indicator can bind to `Download.IsRunning`.

An exception from the method is thrown on the thread the command was invoked from, which for a button is the UI thread, as one from an ordinary command would be. Calling `ExecuteAsync()` yourself returns the task instead, so the exception goes to whoever awaits it. The task's result is true when the command ran and false when it was skipped because a run was still going. The classes can be used on their own too, `new AsyncCommand(DownloadAsync)`.

## Validation
BaseViewModel implements INotifyDataErrorInfo. Validation rules are functions that return an error (a message or any other object), or null when the state is valid:
```cs
public Contact()
{
	Validate(nameof(NationalPhoneNumber), () =>
	{
		if (string.IsNullOrEmpty(NationalPhoneNumber))
			return "Phone number is required.";
		else if (NationalPhoneNumber.Length < 10)
			return "Phone number must be at least 10 digits.";
		return null;
	});

	ValidateWhole(() => string.IsNullOrEmpty(FirstName) && string.IsNullOrEmpty(LastName) ? "A name is required." : null);
}
```
Rules run when they're added, so a new object reports its errors straight away. After that a rule added with Validate runs every time its property is set, and a rule added with ValidateWhole runs every time any property is set. Whole object errors are returned by `GetErrors(null)` or `GetErrors("")`. ErrorsChanged is raised after a validation run that finds errors or clears them.

## What gets tracked
A Define expression is searched for chains of property and field reads that start from the view model, a captured variable or a static member. Every property along a chain is tracked when the object it's read from implements INotifyPropertyChanged, however deep the chain goes:
```cs
Define(() => Recipient, () => Basket == null || Basket.Customer == null ? "nobody" : Basket.Customer.FirstName);
```
Here a change to `Basket`, to the basket's `Customer` or to the customer's `FirstName` recalculates Recipient. Casts inside a chain are followed, and any collection a chain leads to is tracked along with its items, whether it's held in a property, a field or a captured variable.

## Limitations
- Fields can't notify, so assigning a new object to a field isn't seen. Changes inside the object the field holds are.
- A chain stops at a method call or an indexer. For `GetCustomer().FirstName` nothing is tracked.
- Inside a lambda, such as `Invoices.Sum(inv => inv.Customer.Discount)`, the items of the collection are tracked but objects reached through an item are not. A change to an invoice recalculates; a change to its customer's `Discount` doesn't.
- The default given to Get is worked out on every read, before Get is called, even when the property has a value. Keep it to a constant; set anything that has to be looked up or built in the constructor instead.
- The type of the default is the type Get returns. `public double Price => Get(0)` is a Get of an int, which works until a double is stored and then throws an InvalidCastException saying so. Write `Get(0.0)` or `Get<double>()`.
- HasErrors is a public property, so a serializer that writes public properties will include it.

# Getting started

## About this manual

UniPOS runs the till of a restaurant, café, crepe shop, bar or shop: orders, payments in dollars and Lebanese pounds, kitchen tickets, stock and reports. **Daily work** is for everybody at the till; **Running the place** is for managers; **Setting up** is for admins.

The pictures show a demo place called Crepe Corner. Words in [[=this colour]] are the names of buttons and pages, exactly as they are on the screen.

> A page or button in this manual isn't on your screen? Your account may not include it (see below), or the place doesn't use it and it is off in [[Nav.Settings]] → [[Features.Section]].

### Who can do what

| | [[Enum.UserRole.Waiter]] | [[Enum.UserRole.Cashier]] | [[Enum.UserRole.Manager]] | [[Enum.UserRole.Admin]] |
|---|---|---|---|---|
| Take orders, send them to the kitchen, print bills | ✓ | ✓ | ✓ | ✓ |
| Take payments and run a cash drawer | | ✓ | ✓ | ✓ |
| Customers, sales history, deliveries | | ✓ | ✓ | ✓ |
| Refunds, voids, taking sent items off an order | | | ✓ | ✓ |
| Menu prices, stock, purchases, reports, exchange rate | | | ✓ | ✓ |
| Accounts of cashiers and waiters, floor plan | | | ✓ | ✓ |
| All accounts, settings, features, backups | | | | ✓ |

When a cashier needs something only a manager may do, such as a big discount, a [[Approval.Title]] window opens. The manager types their username and password there, and the cashier carries on.

## Starting and signing in

1. Double-click **UniPOS** on the desktop. The start screen shows while the program connects to its database.
2. Choose English or العربية at the top of the sign-in screen.
3. Type your username and password and press [[Login.SignIn]].

!row splash, login | The start screen and the sign-in screen

The first time you sign in, or after a manager reset your password, you are asked to choose a new one of at least 6 characters.

### Your own menu

Press your name at the bottom of the side menu to:

- change the language, or make the text bigger or smaller
- [[Shell.ChangePassword]]
- set [[Pin.Change]], a short number for changing user quickly: 4 to 8 digits, or 6 to 8 for managers and admins
- open this manual on the till: [[Shell.Manual]]
- [[Shell.SignOut]]

### Changing user quickly

On a till that several people share, press [[Pin.Switch]] at the top of the screen, press your name and type your PIN. Only people who have a PIN are in the list.

!img switch-user | Press your name, then type your PIN | 58

## Finding your way around

!dots register | 14.5,16; 57.5,8; 67,8; 78,8.6; 97,8; 13.5,95.5 | The register, with the parts that are on every page

1. **Side menu:** the pages your account can open.
2. **Exchange rate:** pounds for one dollar. Managers press it to change it.
3. [[Pin.Switch]]: another person takes over the till.
4. **Shift:** green when your cash drawer is open, yellow when it isn't.
5. **Full screen** on or off.
6. **Your name:** language, text size, password and signing out.

> Search boxes find words in any order, and parts of words: "cheese chick" finds Chicken & cheese crepe. {F1} shows every keyboard shortcut.

# Daily work

## Opening the cash drawer

Payments need an open drawer. Do this once at the start of your shift.

1. Open the [[Nav.CashDrawer]] page.
2. Count the money you start with (the float) and type it, dollars and pounds apart.
3. Press [[Shift.OpenShift]].

!img drawer-open | Type the float in dollars and in pounds | 88

**The last cashier's drawer is still open?** The app offers two choices:

- [[Shift.ContinueDrawer]]: their money and sales become yours to look after. The hand-over is printed on the Z report.
- [[Shift.CountAndClose]]: count their cash, close their shift, then open your own.

## Taking an order

!dots register | 18.5,11.5; 66.2,18.2; 38.5,34; 70.6,12.5; 82.8,12.5; 97.8,12.5; 86.5,24.5; 80,91 | The register with item cards, for touch screens

1. **Categories:** show only that part of the menu.
2. **Search:** find an item by name or code.
3. **Item cards:** tap to add. The number on a card is how many are in the order.
4. [[Enum.OrderType.EatIn]] or [[Enum.OrderType.Takeaway]].
5. **Name to call** when the order is ready (optional).
6. **Customer:** choose or add one.
7. **− and +** change how many.
8. [[Register.Pay]] takes the payment.

A barcode scanner works at any time: scan a can or a bottle and it is added.

### Options and combos

Some items ask questions, such as size, milk or fillings. Choose the answers and press [[Picker.Add]]. **Pick 1** has to be answered; **Optional** can be skipped. A combo asks what goes in each part.

!row options, combo | The questions of a cappuccino, and of a combo

### Changing a line of the order

Tap a line to open its buttons: [[Touch.Quantity]], [[Common.Note]] (printed for the kitchen, like "no onions"), [[Common.Discount]], [[Common.Price]] and [[Common.Remove]].

!img register-line | Tap a line for its buttons | 88

### Discount on the whole order

Press [[Common.Discount]], choose [[Discount.Percent]] or [[Discount.Fixed]], type it and press [[Common.Apply]]. Above your limit, a manager has to approve.

!row discount, approval | A discount on the order, and a manager approving a bigger one

### Putting an order aside

- [[Touch.Hold]] puts an order aside that hasn't gone to the kitchen, for example when the customer forgot their wallet. Give it a name.
- Bring it back with [[Touch.More]] → [[Touch.Resume]].
- [[Touch.More]] also has the note printed on the receipt, [[Touch.OnlineOrder]] and [[Register.ClearSale]].

> To send an order to the kitchen now and take the payment later, use [[Orders.ButtonKeepOpen]] instead. See the chapter on open orders.

## Taking the payment

!img payment | $20 and 500,000 LBP received for a bill of $22

1. Press [[Register.Pay]].
2. **Cash:** type what the customer hands you in dollars, in pounds or in both. The buttons under the boxes fill in common notes, and [[Payment.Exact]] means no change.
3. Read the **change** in the green box. [[Payment.ChangeIn]] chooses dollars, pounds or both. If you are short of one currency, type what you can give and the app works out the rest in the other.
4. Press [[Payment.Complete]].

The receipt prints or opens on the screen, the drawer opens for cash, and the kitchen tickets print. Press [[Register.NewSale]] for the next customer.

!row receipt, display | The receipt, and the second screen that faces the customer

### Other ways to pay

- **Card or wallet:** take the money on your card machine first. Then type the amount, press [[Enum.PaymentMethod.Card]] or [[Enum.PaymentMethod.MobileWallet]], and complete the sale. The machine's code can go in the reference box.
- **Part card, part cash:** add the card amount first. What is left is the cash due.
- **Store credit or points:** choose the customer on the order; their credit and points then show while paying.
- **Sharing a bill evenly:** press 2, 3, 4 or 5 under [[Payment.SplitCaption]] and take each part one after the other.
- **Tip on a card:** type it in the tip box, if your place uses card tips. The tips are paid to the staff when the shift closes.

>! UniPOS records card payments; it doesn't charge the card. Always check that the card machine approved it.

## The list layout and the keyboard

On tills with a keyboard and mouse, the register can show the order as a table. An admin chooses it in [[Nav.Settings]] → [[Display.ScreenSection]] → [[Display.RegisterKeyboard]]. Prices and rules are the same in both.

!img register-list | The list layout | 88

| Key | What it does |
|---|---|
| {F1} | List of all shortcuts |
| {F2} | Search for an item |
| {F3} | Change the price of the line |
| {F4} | Customer |
| {F6} | Quantity |
| {F7}  {F8} | Discount on the line, discount on the order |
| {F9}  {F10} | Hold the order, bring back a held one |
| {F11} | Online order |
| {F12} | Pay |
| {Ctrl+S} | Keep the order open, or send what was added |
| {Ctrl+O} | Open orders |
| {+}  {−}  {Delete} | More, fewer, remove the line |
| {Ctrl +}  {Ctrl −}  {Ctrl+0} | Bigger text, smaller text, normal size |

## Open orders and tables

An open order goes to the kitchen now and is paid at the end. Every till sees it.

### Without tables

1. Ring up the items and press [[Orders.ButtonKeepOpen]]. Type a name, such as the customer's. The kitchen tickets print.
2. To add something, press [[Orders.ButtonList]], choose the order and press [[Orders.Open]]. Add the items and press [[Orders.ButtonSend]]: only the new items go to the kitchen.
3. [[Orders.ButtonBill]] prints the bill, and [[Register.Pay]] takes the payment.

!img open-orders | The open orders of all tills | 80

### With tables

!img tables | White is free, green is busy, yellow has its bill printed

1. On the [[Nav.Tables]] page, press a free table and type how many people sit there.
2. Add the items and press [[Orders.ButtonSend]].
3. Press the table again to add more, print the bill or pay.

[[Tables.Move]] takes a party to another table. [[Tables.Merge]] puts two tables on one bill. Tick [[Tables.StartHere]] if this till should always begin with the tables.

!img table-order | An order at a table: everything about it is in the bar at the top | 88

### Splitting a bill

- **By items:** press [[Orders.Split]], choose what goes on the new bill and press [[Orders.SplitMake]]. Each bill is then paid by itself.
- **Evenly:** use [[Payment.SplitCaption]] while paying.

!img split | One Nutella crepe and one chicken crepe move to a bill of their own | 55

### Taking off something already sent

The kitchen may have made it already, so this needs a manager and a reason. The kitchen gets a ticket saying not to make it, and the report lists it. [[Orders.Cancel]] does the same for the whole order.

### Courses

If your place uses courses, items on hold wait until you press **Fire** for their course. Then their tickets print.

> Waiters send orders and print bills. A cashier or manager takes the payment.

## Online orders and deliveries

For orders by WhatsApp, Instagram or phone.

1. Ring up the items and choose the customer.
2. Press [[Touch.More]] → [[Touch.OnlineOrder]].
3. Choose where the order came from, the delivery company or driver, the fee and the address. Press [[OnlineSale.Apply]].
4. Press [[Register.Pay]]. If the delivery company collects the money, choose [[Enum.PaymentMethod.Delivery]]: the company owes you the amount and it isn't in your drawer.

!img online | Where the order came from and who delivers it | 42

### When the company pays you

!img deliveries | Orders the delivery companies still have to pay for | 88

1. Open [[Nav.Deliveries]] and tick the orders the company paid for, or scan their invoices.
2. Press [[Deliveries.ReceiveButton]] and choose how the money came.
3. Type the amount and press [[Deliveries.Record]]. If the company kept its fee or paid less, the difference is recorded.

Save each company or driver once under [[Partners.Button]], with their usual fee.

## Kitchen tickets

Each item prints at the station that makes it, such as the kitchen or the bar. If a printer is off or out of paper, the till says so and a red number shows next to [[Nav.Kitchen]].

1. Fix the printer.
2. Open [[Nav.Kitchen]] and press [[Kitchen.PrintWaiting]].

[[Kitchen.PrintAgain]] prints a lost ticket once more, marked as a reprint.

!img kitchen | Two tickets are waiting for a printer | 88

## Customers

A customer isn't needed for a normal sale. Choose one for online orders, store credit and loyalty points.

- **On the register:** press the customer button, search by name or phone, and press [[Customers.SelectButton]]. [[Customers.NewButton]] adds someone.
- **On the [[Nav.Customers]] page:** see their details and what they bought. Allergies and favourite orders go in the notes.

!row customer-picker, customer-editor | Choosing a customer, and adding a new one

## Past sales and refunds

### Finding a sale

Open [[Nav.SalesHistory]], choose the dates and search by receipt number, customer or item. [[History.Reprint]] prints the receipt again.

!img history | The sales of the last days, with the details of the chosen one | 88

### Giving money back (managers)

1. Open [[Nav.Returns]], scan or type the receipt number and press [[Returns.Find]]. You can also press [[History.ReturnItems]] in the sales history.
2. Type how many of each item come back.
3. Choose the reason and how the money goes back.
4. Press [[Returns.Process]].

!img refund | One cappuccino is refunded | 88

### Which one do I use?

| | When |
|---|---|
| [[Nav.Returns]] | The customer gets money back for some or all items. Works after the shift is closed too. |
| [[History.VoidSale]] | The whole sale was a mistake and its shift is still open. It stays in the history, marked as voided, with the reason. |
| [[History.DeleteSale]] | A test sale, while its shift is still open. It disappears for good and can't be brought back. |

A sale with refunded items can't be voided or deleted.

## Closing the day

### Taking money out or putting it in

On the [[Nav.CashDrawer]] page, under [[Shift.CashInOut]], choose [[Shift.PayOutOption]] or [[Shift.PayInOption]]. Type the amount and the reason, and press [[Shift.Record]]. Do this for every expense paid from the drawer, or the count won't match.

### Counting and closing

1. On the [[Nav.CashDrawer]] page, go down to [[Shift.EndOfDay]].
2. If card tips are shown, take them out for the staff first.
3. Count all the cash, including the float. Type the dollars and the pounds.
4. **Over / (short)** shows the difference from what should be there. If it isn't zero, count again.
5. Press [[Shift.CloseAndPrint]].

!row drawer, drawer-close | What should be in the drawer, and the count at the end of the day

Orders that are still open stay open for the next shift. A backup is made after closing, if automatic backups are on.

!img zreport | The Z report: the whole shift on one slip | 42

> [[Shift.PrintX]] prints the same figures during the shift without closing it.

# Running the place

## The menu

!img menu | Every item with its price and the questions it asks | 88

### Adding or changing an item

1. Open [[Nav.Products]] and press [[Products.NewButton]], or choose an item and press [[Common.Edit]].
2. Fill in the name, category and price.
3. [[Menu.Station]]: which station prints its ticket.
4. Tick the questions the till asks for it, under [[Menu.OptionsTitle]].
5. Press [[ProductEditor.Save]]. [[ProductEditor.SaveAndSimilar]] keeps the details for the next item.

!img item-editor | A cappuccino that asks for size, milk and sugar | 82

- **Photo:** shown on the item's card. Without one, the card has its category's colour.
- [[Menu.TrackStock]]: only for things you buy ready, like cans, bottles and snacks. Items you make use a recipe instead.
- [[Menu.SoldOut]]: tick it when you run out today, untick it when it is back.

### Categories and questions

- [[Nav.Categories]]: the groups at the top of the register, each with its colour.
- [[Nav.Modifiers]]: the questions, such as size or extras. **At least 1** means it must be answered. **At most 1** means one answer only. An option can add to the price.

!row modifiers, categories | The questions of the menu, and the colours of the categories

### Combos

In the item's window, tick [[Combos.IsCombo]] and add its parts, such as a crepe and a drink. Choose which items the customer can pick for each part. A choice can add to the price.

## Happy hour and menus by time

On the [[Nav.TimeRules]] page, press [[TimeRules.NewButton]] and choose what happens:

- [[Enum.TimeRuleKind.PercentOff]]: for example 20% off hot drinks from 5 to 7.
- [[Enum.TimeRuleKind.FixedPrice]]: everything chosen costs the same.
- [[Enum.TimeRuleKind.OnlyThen]]: a breakfast menu that can't be sold in the evening.

Then choose the days, the hours, and the categories or items. The register follows the clock by itself. If two rules apply, the customer gets the lowest price.

!img happy-hour | 20% off hot drinks, every day from 5 to 7 | 88

## Stock of cans, bottles and snacks

!img inventory | What is in stock, and every movement of the chosen item | 88

Sales take these items out of stock by themselves. On the [[Nav.Inventory]] page:

- [[Inventory.AdjustStock]]: goods that came in, broke or got lost, with the reason.
- [[Inventory.StockCount]]: type what you counted on the shelf, and the stock becomes that number.
- [[Inventory.ReorderLevel]]: from what number an item is shown as low.

## Ingredients, recipes and waste

With recipes, selling a crepe takes its flour, eggs and cheese out of stock, and you see what each item really costs.

### 1. Ingredients

On [[Nav.Ingredients]], press [[Ingredients.NewButton]]. Say how it is measured, how much one pack holds and what a pack costs. Write quantities the way you say them: `250 g`, `2.5 kg`, `1.5 l`, `12`.

!row ingredients, ingredient-editor | The ingredients, and how one of them is bought

### 2. Recipes

On [[Nav.Recipes]], choose an item, add its ingredients with the quantity for **one**, and press [[Common.Save]]. The cost and the food cost percentage show at the bottom. Under [[Recipes.FilterOptions]], say what an option adds or leaves out: "No onions" is `-20 g`.

!img recipes | What one chicken and cheese crepe uses and costs | 88

### 3. Waste

On [[Nav.Waste]], press [[Waste.RecordButton]] for anything thrown away, with the reason. [[Waste.Undo]] takes a wrong entry back.

!row waste, waste-editor | The waste log, and adding to it

> Sales are never stopped because an ingredient ran out on paper. A stock below zero means it is time to count it.

## Buying from suppliers

!img purchase-orders | An order to a supplier | 88

1. Save the supplier once on [[Nav.Suppliers]].
2. On [[Nav.PurchaseOrders]], press [[Purchasing.NewButton]], choose the supplier and add the items or ingredients. [[Purchasing.AddLowStock]] adds what is running low.
3. Press [[Purchasing.SaveOrder]], print it or send it, then [[Purchasing.MarkOrdered]].
4. When the goods arrive, press [[Purchasing.ReceiveStock]], check the quantities and press [[Purchasing.BookIntoStock]]. If something is missing, receive the rest later.

!img receive | Type what really arrived | 68

## Reports

!img reports | The overview: sales, profit and the average bill

1. Open [[Nav.Reports]] and choose the dates, or press a button such as [[Common.Today]] or [[Common.ThisMonth]].
2. Press [[Reports.Run]].
3. Choose a section at the side. [[Common.ExportCsv]] saves a table for Excel, and [[Reports.PrintSummary]] prints one page.

| Section | What it answers |
|---|---|
| [[Reports.Overview]] | How much did we sell and earn? |
| [[Reports.TopProducts]] | What sells best, and what earns most? |
| [[Reports.FoodCost]] | What do our ingredients really cost us? |
| [[Reports.DiscountsVoids]] | Who gave discounts or took items off orders, and why? |
| [[Reports.CashShifts]] | Which drawers were short or over? |
| [[Reports.OrderTypes]] | Eat in, takeaway or delivery? |

!row reports-top, reports-foodcost | The best sellers, and the real food cost

## Staff accounts and the exchange rate

### Staff accounts

Give everybody their own account, so that reports show who did what.

1. Open [[Nav.Users]] and press [[Users.NewButton]].
2. Type a username and full name, and choose the role.
3. Type a first password. The person chooses their own when they sign in.
4. Give them a PIN if they share a till.

!row users, user-editor | The accounts, and changing one of them

- **Forgot a password:** choose the person and press [[Users.ResetPassword]].
- **Somebody leaves:** press [[Users.Deactivate]]. They can't sign in any more and their history stays.
- Managers can change the accounts of cashiers and waiters; admins can change all of them.

### The exchange rate

Press the rate at the top of the screen, type the new one and press [[Rate.Save]]. All tills use it straight away, and every change is kept with the name of who made it.

!img rate | Pounds for one dollar | 48

# Setting up

## The first start

1. Sign in with `admin` and the password `admin123`, and choose a new password. **Write it down and keep it safe.**
2. In [[FirstRun.Title]], type the name of the place, choose what kind of place it is, and check the tax rate and the exchange rate.
3. Tick the sample menu if you want to start from an example.
4. Press [[FirstRun.Save]].

!img firstrun | The kind of place decides which features start switched on | 55

Then go through these pages in order. Skip what you don't use:

| Page | What to do |
|---|---|
| [[Nav.Settings]] | Address, tax, printers, features (next chapter) |
| [[Nav.Categories]] | The groups of the menu and their colours |
| [[Nav.Modifiers]] | The questions: size, milk, extras |
| [[Nav.Products]] | The items with their prices |
| [[Nav.Tables]] | [[Tables.Edit]]: areas and tables |
| [[Nav.Ingredients]], [[Nav.Recipes]] | What the kitchen buys, and what each item uses |
| [[Nav.Users]] | An account for everybody |

### Drawing the floor plan

On [[Nav.Tables]], press [[Tables.Edit]]. Add an area with [[Tables.AddArea]] and tables with [[Tables.AddTable]], drag them to where they stand, and press [[Tables.SavePlan]]. Press a table to change its name, seats or shape.

!img tables-edit | Drag the tables to where they stand | 88

## Settings

Choose a section at the side. Changes count only after you press [[Settings.SaveButton]].

!row settings, settings-features | The store's details, and the features

| Section | What is in it |
|---|---|
| [[Settings.Store]] | Name, address, phone, tax number and logo |
| [[Features.Section]] | Switch off what you don't use; nothing recorded is lost. Some can differ from till to till |
| [[Settings.Receipts]] | Language, width (42 for 80 mm paper, 32 for 58 mm), the text at the bottom, the logo |
| [[Settings.PricingTax]] | Tax, service charge, the biggest discount a cashier can give, days allowed for returns |
| [[Settings.Loyalty]] | Points earned for spending, and what a point is worth |
| [[Settings.Lbp]] | Pounds on or off, rounding, and whether prices are typed and shown in dollars or pounds |
| [[Print.Section]] | The receipt printer and cash drawer of this PC |
| [[Kitchen.StationsSection]] | One line for each station, with its printer |
| [[Display.Section]] | A second screen that shows the customer the items, total and change |
| [[Display.ScreenSection]] | Item cards or list, text size and font |

!row settings-pricing, settings-lbp | Tax and discounts, and Lebanese pounds

### Printers

1. Install the printer in Windows first.
2. Choose it under [[Print.Section]] and press [[Print.Test]]. Do this on every till.
3. If a cash drawer is plugged into it, tick the box for it and press [[Drawer.Test]].
4. Under [[Kitchen.StationsSection]], choose a printer for each station. All tills use it, unless you choose another one for this PC.

!row settings-printers, settings-screen | The printers, and the screen of this PC

### Your own logo

Press your name → [[Logo.MenuItem]] → [[Logo.Choose]], and pick a square picture. It replaces the UniPOS logo on the sign-in screen and in the side menu of every till.

## Backups, online reports and the license

### Backups

In [[Nav.Settings]] → [[Settings.Data]]:

1. Choose a backup folder on **another disk**, a USB disk or a synced folder. A backup on the same disk is lost with it.
2. Tick automatic backups. They run on a schedule and after each shift closes.
3. Press [[Settings.BackupNow]] and check that it is in the list.

Automatic backups older than 30 days are removed; the ones you make yourself stay. To restore a backup, call your supplier.

!img settings-backup | Online reports and backups | 88

### Online reports

Owners and managers can see sales, profit, drawers and stock on their phone, also when the shop PC is off. Press [[Online.SetUp]] and follow the steps. It takes about 5 minutes and uses a free Cloudflare account. Then open the link on the phone and sign in with the same username and password as on the till. Cashiers and waiters can't sign in there.

### License

Without a license, UniPOS is a free trial for 7 days. To go on, press [[License.EnterNewKey]], copy **this PC's ID**, send it to your supplier and type the key you get back. Each PC needs its own key.

## When something goes wrong

| What you see | What to do |
|---|---|
| The program can't connect to the database | Check that the main PC is on and that the network cable is in. Wait a minute after Windows starts, then try again |
| **No open shift** when you want to pay | Open the drawer on [[Nav.CashDrawer]] |
| Another cashier's drawer is open | Continue it, or count and close it. If it is open on another PC, close it there or ask a manager |
| A ticket didn't print | Check the printer's power, paper and cable. Then [[Nav.Kitchen]] → [[Kitchen.PrintWaiting]] |
| The receipt doesn't print | Test the printer in [[Nav.Settings]] → [[Print.Section]]. Print it again from [[Nav.SalesHistory]] |
| The drawer doesn't open | Its cable goes into the receipt printer. Press [[Drawer.Test]], and try another [[Drawer.Signal]] |
| The exchange rate changed while you were paying | Check the new amounts and complete the sale again |
| The order changed at another till | Open it again to see the latest, then make your change |
| An item isn't on the register | See if it is marked [[Menu.SoldOut]], switched off, or only served at other hours |
| A page is missing | Your account doesn't include it, or it is off in [[Features.Section]] |
| Wrong password | Ask a manager to reset it. An admin's password is reset by another admin |
| The text is too small or too big | {Ctrl +} and {Ctrl −}, or your name → text size |

>! With several tills, the main PC has to stay on while the others work, and all tills must have the same version.

<img src="docs/logo.svg" alt="" width="72">

# UniPOS

A Windows point-of-sale system for places that serve food and drinks: crepe shops, fast food, cafés, bakeries, restaurants,
bars and food trucks. It is built from features that are switched on or off, and each kind of place starts with the ones it
usually needs. Several tills can share one database, every screen is in English and Arabic, and cash is taken in dollars and
Lebanese pounds.

Built with **C# / .NET 10 (LTS) / WPF** (MVVM) and **Entity Framework Core + SQL Server**.

> UniPOS grew out of the Clothing Store POS. It has its own program name, database, folders and license keys, so both can
> run on one PC without touching each other.

**How to use it:** the user manual, with pictures, in [English](docs/UniPOS-Manual-en.pdf) and [Arabic](docs/UniPOS-Manual-ar.pdf). 
In the app: press your name → **User manual**.

To install it for a customer, follow [INSTALL.md](INSTALL.md). Contents of this file: [features](#features) ·
[getting started](#getting-started-for-developers) · [licensing](#licensing-selling-the-app) ·
[how it works](#how-it-works) · [hardware](#hardware) · [development](#development)

## Features

### Switched on or off (Settings → Features)

The first time an admin signs in, the POS asks what kind of place it is. That sets the switches below; each one can be changed
later. What is off disappears from the screens, and nothing recorded with it is deleted.

| Feature | What it does | Crepe shop, fast food | Café | Restaurant | Bar | Food truck |
| --- | --- | :-: | :-: | :-: | :-: | :-: |
| **Kitchen and bar tickets** | Each order prints a ticket at the station that makes it (kitchen, bar, drinks...). A ticket that fails to print waits on the **Kitchen tickets** page | ● | ● | ● | ● | ● |
| **Order numbers** | A number for each order, starting again at 1 every day, on the receipt and the tickets | ● | ● | | | ● |
| **Eat in or takeaway** | The till asks, and the kitchen ticket says which \* | ● | ● | ● | | ● |
| **Open orders** | Orders that stay open: add rounds, print the bill, split it, pay at the end. Every till sees them | | ● | ● | ● | |
| **Tables and floor plan** | Free, busy and waiting-to-pay tables; move and join them; guests and server on each order | | | ● | | |
| **Courses** | Starters now, mains on hold until they are fired | | | ● | | |
| **Service charge** | A percentage on eat-in orders; a manager can take it off | | ● | ● | ● | |
| **Card tips** | Added to a card payment, kept apart from sales, paid out of the drawer when the shift closes | | ● | ● | ● | |
| **Happy hour and time menus** | Cheaper at certain hours, or only served then (breakfast) | | | | ● | |
| **Prices by order type** | Another price for takeaway or delivery | | | | | |
| **Combos** | Several items at one price: the till asks which burger, which side, which drink | ● | | | | ● |
| **Age check** | Asks the customer's age before alcohol or tobacco, once per order, and keeps who confirmed it | | | | ● | |
| **Ingredients and recipes** | What each item uses is taken out of stock as it sells; food cost per item; a waste log | | ● | ● | | |
| **Online orders and delivery** | WhatsApp, Instagram, phone... with a delivery fee and what delivery companies owe \* | ● | ● | ● | | |
| **Suppliers and purchasing** | Purchase orders for items and ingredients, received into stock | ● | ● | ● | ● | |

● = on from the start. \* = can also differ on one till.

### Always there

| Area | What it does |
| --- | --- |
| **Register** | Item cards for a touch screen, with photos or colours, or a list for keyboard and mouse: each till chooses. Pick from the menu or search by name, code or barcode; options ("Large", "oat milk", "no onions") and a note for the kitchen on each item; line and cart discounts with a limit for cashiers; hold and resume |
| **Menu** | Items with a category, price, cost, station and code; modifier groups shared by many items; "sold out for now"; packaged goods can be counted in stock and scanned |
| **Payments** | Cash in dollars and pounds, card, wallet, store credit and loyalty points, in any mix; a bill split evenly between people; change in either currency; prices typed and shown in dollars or pounds; receipts on 58/80 mm or A4 |
| **Refunds** | By receipt number, all or part of it, back the way it was paid or as store credit. Managers only |
| **Sales history** | Search, reprint, void or delete a sale (managers), export |
| **Customers** | Profiles with address, purchase history, loyalty points and store credit |
| **Cash drawer** | One drawer per till: opening float, pay-ins and pay-outs, hand-over between cashiers, X and Z reports, over/short in each currency |
| **Reports** | See [Reports](#reports) |
| **Online reports** | The owner and managers see the figures on their phone, even with the shop's PC off. Free, on the shop's own Cloudflare account (INSTALL.md, section 5) |
| **Users** | Admin, manager, cashier and waiter; a PIN to switch user quickly on a shared till |
| **Admin** | Tax (included or added), service charge, receipts, loyalty, store logo, and automatic verified backups |

## Solution layout

```
UniPOS.sln
├── src/UniPos.Core        Entities, pricing, menu and recipe rules, receipts, features, texts (no dependencies)
├── src/UniPos.Data        EF Core DbContext, migrations, business services, sample menus, online reports
├── src/UniPos.Desktop     The WPF app (CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting)
├── tests/UniPos.Tests     xUnit tests against a real SQL Server
├── tools/                 License Maker (for the vendor only) and its command-line version
├── cloud/reports-worker   The online reports website (Cloudflare Worker + D1), published by the POS for each shop
└── docs/                  The logo, the user manual in two languages, and what the manual is made from
```

All business rules (prices, stock, discount limits, payments, refunds, drawers) live in the `UniPos.Data` services and are
covered by tests. The screens only call them.

## Getting started (for developers)

You need Windows 10/11, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and SQL Server 2016 or later;
the free [Express](https://www.microsoft.com/sql-server/sql-server-downloads) edition is enough. The default connection
expects an instance named `SQLEXPRESS` on this PC, with Windows sign-in.

```powershell
dotnet run --project src/UniPos.Desktop
```

The first start creates the `UniPOS` database. A development (Debug) build also loads a demo crepe and coffee menu, customers
and users:

| User | Password | Role |
| --- | --- | --- |
| `admin` | `admin123` | Admin (a new password is asked at the first sign-in) |
| `manager` | `manager123` | Manager (demo data only) |
| `cashier` | `cashier123` | Cashier (demo data only) |

A release build starts with only `admin` and an empty menu; the setup screen offers a sample menu for the kind of place.
To load the demo data in a release build too, set `"SeedDemoData": true` before the first start. Delete the demo users before
real use.

### Configuration (`src/UniPos.Desktop/appsettings.json`)

```jsonc
{
  "ConnectionStrings": {
    "Pos": "Server=.\\SQLEXPRESS;Database=UniPOS;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "Pos": {
    "SeedDemoData": true // optional: demo menu and users on the first start (default: Debug builds only)
  }
}
```

Environment variables override it, e.g. `ConnectionStrings__Pos=...`.

### Publishing a build

```powershell
dotnet publish src/UniPos.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The `publish` folder runs on any supported PC without .NET. A release build needs your public key in
`src/UniPos.Desktop/licensing.json`; to build one without it for testing, add `-p:AllowUnlicensedBuild=true`.

## Licensing (selling the app)

Each PC needs a license key signed by you. The key names the store, the PCs it is valid on and the last valid day. A PC
without one runs a 7-day trial.

**License Maker** (`tools/UniPos.LicenseMaker`) is a small Windows app for you only: never give it to customers.

```powershell
dotnet publish tools/UniPos.LicenseMaker -c Release -r win-x64 --self-contained -o C:\LicenseMaker
```

1. **Once:** click **Create new keys…** and choose a folder (e.g. `Documents\UniPOS Licenses`, never the Clothing Store POS's
   key folder). Back it up: it holds `private.pem`, without which you can't renew anyone, and the customer list. Click
   **Copy public key for the app**, paste it into `licensing.json` with your name, phone and email, then publish the POS.
2. **New customer:** the app shows **this PC's ID** (e.g. `7KQ2-M9XD-ABCD-EFGH`). In License Maker type the store's name, paste
   the ID (several tills can share one license), choose how long, and click **Generate key**. Send it with
   **Copy WhatsApp message** or **Save .lic file…**; the customer pastes it on the activation screen.
3. **Renewing:** the list shows each store's last day, orange from 30 days before and red once expired. Click the store, choose
   how long and **Generate key**. Renewing early adds to the days left.

`tools/UniPos.LicenseTool` does the same from the command line and writes to the same customer list.

On the customer's PC a banner warns from 30 days before the last day. After it, only the activation screen opens until a new
key is entered. Copying the program to another PC doesn't copy the license (its ID is different), and setting the clock back
doesn't help.

Honest limits: a check that runs on the customer's PC can be removed by someone determined enough (.NET programs are easy to
decompile; an obfuscator makes it harder). Reinstalling Windows changes the PC's ID, so that customer needs a new key.

## How it works

### A day at the till

1. **Cash drawer:** open a shift with the float, in dollars and pounds. Check the rate in the top bar (a manager clicks it to
   change it).
2. **Register:** pick the items and their options, choose eat in or takeaway, then **Pay** (F12). The tickets print at their
   stations and the receipt at the till.
3. **Orders paid later:** press **Keep open** (Ctrl+S) instead and give the order a name, or start from the **Tables** page.
   Add rounds with **Send**; **Print bill**, then take the payment or split it.
4. **Closing:** pay out the card tips shown, count the drawer, close the shift and print the Z report. A backup follows.

### The register: touch or keyboard

Each till has its own layout, in **Settings → Screen (this PC) → Register**. Prices, stock, limits and approvals are the same in both.

* **Item cards (touch screen)**, the layout a till starts with. The categories stay on top; tap a card to add the item, and the
  number on it is how many are in the order. Tap a line of the order for its quantity, note, discount, price or to remove it.
  **More** has the sale note, resume, online order, the drawer and clear. Quantity, price, discount and payment windows show
  number keys. For names and notes, use Windows' own touch keyboard.
* **List (keyboard and mouse):** the menu at the side and the sale as a table, with the F-keys on the buttons.
* A card shows the item's **photo**, or its **category's colour** when it has none. Choose the photo in the item's window on the
  **Menu** page (JPEG or PNG; it is cropped and shrunk for you) and the colour on the **Categories** page. A category without a
  chosen colour gets one of its own, so nothing has to be set up.
* A scanner works in both. In the touch layout no box has to be selected first.

### Open orders, tables and courses

* Everything on an open order went to the kitchen. Taking an item off, or cancelling the order, needs a manager and a reason;
  the station gets a VOID ticket and the report lists it.
* **Split bill** moves items to a bill of their own. To share one bill evenly instead, choose **Split evenly** while paying.
* An order keeps the prices it was ordered at, also when happy hour ends before it is paid.
* With courses, items on hold print only when you **Fire** their course. Those can be taken off freely: nobody made them yet.
* Two tills can't overwrite each other: the second one is told that the order changed.
* **Waiters** take orders and print bills. A cashier or manager takes the payment.

### Menu

* On the **Menu** page, choose where each item is **made** (its station), or "No ticket" for what is handed over as it is.
* **Modifiers** are the questions asked when an item is ordered. At least 1 makes the group required; at most 1 allows one answer.
* Tick **Count in stock** only for packaged goods (cans, bottles, snacks). Items made to order use **recipes** instead; an item
  has one or the other.
* Tick **This is a combo** to sell several items at one price. Each item in it prints at its own station and uses its own
  stock or recipe.

### Ingredients, recipes and waste

1. **Ingredients:** add what the kitchen uses, how it is bought (a 25 kg bag) and what a pack costs. Quantities are typed as
   people write them: `250 g`, `2.5 kg`, `1.5 l`, `12`.
2. **Recipes:** say what one of each item uses, and what an option adds or leaves out ("No onions" is `-20 g`). The cost of the
   item follows the prices of its ingredients.
3. Selling takes the ingredients out of stock. A sale is never stopped because an ingredient ran out on paper: the stock goes
   below zero and the page asks you to count it.
4. **Waste:** log what was thrown away and why. A voided sale puts its ingredients back; a refund doesn't, as the food was made.

A recipe can't contain another recipe (a dough or a sauce) yet: enter its ingredients in each item.

### Reports

Choose the dates; every table can be exported to CSV, and **Print summary** prints one page.

| Section | Shows |
| --- | --- |
| **Overview** | Sales, profit, average bill, by day and by hour, against the period before |
| **Top items, categories, options & combos** | What sells, with cost, profit and margin; options picked and what people choose in combos |
| **Food cost** | Cost of the items sold, plus waste and what was missing when counting: the real food cost, as a percentage of sales; each ingredient used, wasted, missing and bought |
| **Order types, tables, servers** | Eat in, takeaway, delivery; bills, guests, average per guest and card tips |
| **Discounts & voids** | Items taken off orders, cancelled orders and voided sales, with who, why and who approved; happy hours, discounts and prices typed lower |
| **The rest** | Customers, payments, online orders and delivery companies, cashiers, returns, cash and shifts, stock |

Sections of features that are off are hidden, unless the dates chosen have something recorded with them.

### Cash in Lebanese pounds

* **Settings → Lebanese pounds** switches them on or off and sets the rounding step (1,000 at first).
* **Type prices in** dollars or pounds: menu items, options, deals, delivery fees, discounts, and prices typed on the register.
  Prices typed in pounds stay the same in pounds when the rate changes. Choosing the other currency turns the whole menu into it,
  after asking; costs stay in dollars.
* **Show prices and totals in** dollars or pounds: on the register, the payment window, the customer display, the receipt and the
  bill. The total is also shown smaller in the other currency. Reports, sales history and the drawer's dollars stay in dollars.
* While paying, type what the customer handed over in dollars, pounds or both, and choose how to give the change.
* An amount to pay in pounds is rounded **up** to the step; change and refunds go to the **nearest** step. Refunds in pounds use
  **today's** rate, but a sale made with prices in pounds gives back the pounds that were paid.
* Managers and admins change the rate from the top bar. Every change is logged, the other tills pick it up within a minute,
  and a sale shown at an old rate is refused.

### The cash drawer belongs to the till

* Each PC has at most one open drawer. When a cashier signs in where somebody else's is still open, the app offers to
  **continue this drawer** (the hand-over is printed on the Z report) or to **count and close it** first.
* A cashier runs one drawer at a time. Managers see every open drawer and can close one that was left open.

### Online orders and delivery companies

1. Ring up the items and press **Online order** (F11). Choose the customer, where the order came from, the delivery company and
   the fee.
2. If the company collects the money, pay with **Delivery company (pay later)**: the amount is owed by the company and isn't
   in the drawer.
3. When it pays, select its orders on the **Deliveries** page and press **Payment received…**. If it kept its fee or paid short,
   the difference is recorded.

Save the companies and drivers once under **Deliveries → Companies & drivers**.

### Searching and shortcuts

* Words match in any order, each anywhere: `cheese chicken` finds "Chicken & cheese crepe".
* Arabic spelling variants match each other (أ إ آ ا, ة ه, ى ي), Arabic digits work like Western ones, and a phone number is
  found however it is typed.
* **F1** lists every shortcut and opens the user manual. The most used on the register: F2 search, F4 customer, F6 quantity,
  F7/F8 discounts, F9/F10 hold and resume, F11 online order, F12 pay, Ctrl+S keep open or send, Ctrl+O open orders.

### Several tills

One PC runs SQL Server and the others connect to it: the steps are in INSTALL.md, section 6. Stock, orders and balances are
protected against two tills changing them at once; the second one tries again or is told what changed.

### Backups

* SQL Server writes the backups on its own PC, into the folder set in **Settings** (empty: the server's default). Use a synced or
  network folder so that a copy survives if that PC fails.
* Backups run when the app starts, after each shift closes and on a schedule (24 hours at first). When a new version has to
  upgrade the database, the backup is taken before anything changes.
* Each one is a full backup in its own file, verified straight away. Automatic ones are deleted after 30 days (the newest 10
  always stay); **Back up now** files are never deleted.
* To restore: close the app on every till and use **Restore Database** in SQL Server Management Studio.

## Hardware

* **Receipt and kitchen printers:** any printer with a Windows driver. Receipt width 42 for 80 mm paper, 32 for 58 mm. The
  receipt printer is chosen per PC (Settings → Printers). Station printers are set once for all tills (Settings → Kitchen and bar
  printers), and a till can use another one for itself.
* **Cash drawer:** plugged into the receipt printer. It opens on cash sales, refunds, pay-ins and pay-outs and shift changes, or
  with **Open drawer**.
* **Customer display:** a second monitor set to *Extend these displays* in Windows. It shows the items, the total in both
  currencies and the change.
* **Barcode scanner:** any scanner that types like a keyboard and sends Enter, for packaged goods and receipts.
* **Touch screen:** any Windows touch screen, 1366 × 768 or more. See [the register](#the-register-touch-or-keyboard).

Card payments are recorded, not processed: take the payment on your card terminal and type its code as the reference.

## Development

```bash
dotnet build UniPOS.sln
dotnet test                                   # needs a SQL Server, see below
dotnet tool restore
dotnet ef migrations add <Name> --project src/UniPos.Data --startup-project src/UniPos.Data
```

Each test makes and drops its own `UniPOS_Test_...` database on a real SQL Server: LocalDB (`(localdb)\MSSQLLocalDB`) unless
`POS_TEST_SQLSERVER` holds a connection string without a database name. For SQL Server Express:

```powershell
$env:POS_TEST_SQLSERVER = 'Server=.\SQLEXPRESS;Integrated Security=True;TrustServerCertificate=True'
```

On Linux, with SQL Server in Docker:

```bash
docker run -d -p 1433:1433 -e ACCEPT_EULA=Y -e 'MSSQL_SA_PASSWORD=Your_password1' mcr.microsoft.com/mssql/server:2022-latest
export POS_TEST_SQLSERVER='Server=localhost;User Id=sa;Password=Your_password1;TrustServerCertificate=True'
```

`EnableWindowsTargeting=true` lets Linux build the WPF project and run the tests; running the app needs Windows.

* **Texts:** every one is in `src/UniPos.Core/Localization/Strings`, in an `.en.json` and an `.ar.json` file with the same keys. Tests
  check that both exist and that no screen has text written into it.
* **The user manual:** change `docs/manual/manual.en.md` and `manual.ar.md`, then run `python docs/manual/build.py` to make both PDFs
  again (needs Python 3 and Microsoft Edge); every build puts them in the `Manual` folder next to the program. Names of buttons and pages come from the app's texts, and the version from
  `Directory.Build.props`. The pictures in `docs/manual/img` show a demo place; replace one when its screen changes.
* **A new feature switch:** add it to `Feature`, to `Presets` (which places start with it) and to `FeatureSet`, with its name and
  hint in the texts.
* **The online reports website** has its own README in `cloud/reports-worker`. When what the POS uploads changes shape, raise
  `FormatVersion` in `OnlineReportsService` and `VERSION` in `src/index.js` together: the past days are then sent again.

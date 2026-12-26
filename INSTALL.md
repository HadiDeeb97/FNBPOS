# Installing UniPOS for a customer

## 0. System requirements

### Main PC (runs the POS **and** SQL Server Express): one-till shops, or the first till of several

|                | Minimum                                   | Recommended                              |
|----------------|-------------------------------------------|------------------------------------------|
| Windows        | Windows 10 64-bit (version 1809 or newer) | Windows 11 64-bit                        |
| Processor      | 2 cores, 2 GHz (Intel Core i3 / Ryzen 3)  | 4 cores (Intel Core i5 / Ryzen 5)        |
| Memory (RAM)   | 8 GB                                      | 16 GB                                    |
| Disk           | SSD with 20 GB free                       | SSD with 50 GB or more free              |
| Screen         | 1366 × 768                                | 1920 × 1080 (touch screen optional)      |

* **Use an SSD.** On a hard disk (HDD), SQL Server and Windows start slowly and searches can take seconds.
* **4 GB of RAM works but is slow**, especially right after Windows starts or while Windows Update runs. The POS
  limits SQL Server to a quarter of the PC's memory (between 1 and 4 GB) so the rest stays usable, but 8 GB is the
  real minimum for a PC that also runs SQL Server.
* Don't run Visual Studio, games or other heavy programs on the till. They take the memory SQL Server needs.
* 32-bit Windows, Windows 7/8 and Windows S mode are not supported. SQL Server **2016 or newer** is required
  (2008/2012/2014 don't work).

### Extra tills (POS only, connected to the main PC's SQL Server)

|                | Minimum                    | Recommended                |
|----------------|----------------------------|----------------------------|
| Windows        | Windows 10 64-bit          | Windows 11 64-bit          |
| Processor      | 2 cores                    | 4 cores                    |
| Memory (RAM)   | 4 GB                       | 8 GB                       |
| Disk           | 1 GB free                  | SSD                        |
| Network        | Same network as the main PC (**wired** network recommended; Wi-Fi works but can drop) |

The main PC must stay on while the other tills are working, and its firewall must allow SQL Server (see section 6).

### Software

* **.NET is not needed**: the published app includes it.
* **SQL Server 2022 Express** (free): see step 2. Express stores up to 10 GB per database, which is many years of
  sales for a busy restaurant.
* **No internet needed** to run the POS. The license and the trial work offline. Internet is only used to send you
  the PC ID and receive the license key.

### Devices (all optional)

| Device                 | What works                                                                                   |
|------------------------|----------------------------------------------------------------------------------------------|
| Receipt printer        | Any printer with a Windows driver; 80 mm (receipt width 42) or 58 mm (width 32) thermal paper |
| Kitchen and bar printers | The same kind of printer, one per station. A network printer (or one shared in Windows) that every till can reach is best |
| Cash drawer            | A drawer plugged into the receipt printer's drawer port (RJ11/RJ12), opened by the POS        |
| Customer display       | A second monitor (HDMI/VGA/DisplayPort), set to "Extend these displays" in Windows            |
| Barcode scanner        | Any USB or Bluetooth scanner in keyboard mode that sends Enter after each scan (cans, bottles, snacks) |
| Touch screen           | Any Windows touch screen, 1366 × 768 or more                                                 |
| Backup disk            | A USB disk or a second drive for backup copies (a backup on the same disk doesn't survive a dead disk) |

## 1. Build a release (on your PC)

**Once:** open **License Maker**, click **Copy public key for the app** and paste it into
`src/UniPos.Desktop/licensing.json`, with your name, phone and email (customers see them on the license screens):

```json
{
  "publicKey": "-----BEGIN PUBLIC KEY-----\n...\n-----END PUBLIC KEY-----",
  "vendorName": "Your name",
  "vendorPhone": "+961 ...",
  "vendorEmail": "you@example.com"
}
```

Keep notes out of this file (put commands in this guide instead).

**Every release:**
1. Pull `main`.
2. Check `<Version>` in `Directory.Build.props`: every change raises it. On any PC, right-click `UniPOS.exe`
   → **Properties → Details** shows it, so you can check every till runs the same version.
3. In a terminal in the project folder (Visual Studio: **View → Terminal**):

```powershell
dotnet publish src/UniPos.Desktop -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The `publish` folder holds `UniPOS.exe`, `appsettings.json` and the `Manual` folder, which the **User manual** button opens
(the `.pdb` files are only for diagnosing crashes; they can be left out). The customer's PC doesn't need .NET.

A release build starts a **new customer with an empty database** (no demo items, customers or users); the setup screen can
add a sample menu to start from. For a demo PC only, add `"SeedDemoData": true` under `"Pos"` in `publish\appsettings.json` before the first start.

Before giving a new version to shops, install it once on a spare PC and go through the checks in section 4.

## 2. Install on the customer's PC

1. Install **SQL Server 2022 Express** (free; 2016 or newer is required, 2008/2012/2014 don't work). Choose **Basic**,
   keep the instance name `SQLEXPRESS`.
2. Copy the `publish` folder to e.g. `C:\UniPOS\` and start `UniPOS.exe` (the first start puts a
   shortcut on the desktop by itself).
3. Start it. The first start creates the empty `UniPOS` database with one user: `admin` / `admin123`
   (a new password is required at first sign-in).
4. **License:** without a key the app runs a **7-day free trial** (orange banner with the days left and your contact).
   To license it, the customer clicks **Enter new license key**, copies **this PC's ID** and sends it to you; make the
   key in License Maker and send it back.
5. **Set up your store:** this screen opens the first time the admin signs in. Type the store's name, choose **what kind of place
   it is** (it decides which features start switched on), the tax rate (11% or 0) and the pound rate, and tick the sample menu
   if it helps to start from one.
6. Go through the checklist below.

### Setting up, in this order

Skip what the place doesn't use. A page that isn't in the side menu is switched off in **Settings → Features**.

| Page | What to do |
|---|---|
| **Settings → Features** | Check the switches with the owner: open orders, tables, service charge, card tips, combos, happy hour, recipes... |
| **Settings** | Address, phone and tax number for the receipts; tax included in the prices or added; the service charge (10% at first, only for eating in); backup folder |
| **Settings → Printers** | This PC's receipt printer, and its cash drawer |
| **Settings → Kitchen and bar printers** | One line per station (Kitchen, Bar, Drinks...) with its printer. All tills use it; a till that prints elsewhere chooses its own |
| **Settings → Screen (this PC)** | On every till: *Item cards* for a touch screen (the default), or *List* for a keyboard and mouse |
| **Categories**, then **Modifiers** | The groups of the menu, each with its colour on the register; then the questions asked when ordering (size, milk, extras, "no onions") |
| **Menu** | Each item with its price, its station and its options, and a photo if you have one (without it, the card shows the category's colour). Tick *Count in stock* only for cans, bottles and snacks |
| **Tables** | **Edit floor plan**: the areas, and the tables with their seats |
| **Happy hour** | Cheaper hours, and menus served only at certain hours |
| **Ingredients**, then **Recipes** | What the kitchen buys and what a pack costs; then what one of each item uses |
| **Suppliers**; **Deliveries → Companies & drivers** | Who sells to the place, and who delivers for it |
| **Users** | Managers, cashiers and waiters. Give each a PIN to switch quickly on a shared till |

**Several tills:** install SQL Server Express on one PC only and point the other tills at it. See section 6 below.

## 3. Updating a customer

Build a new `publish` folder and replace every file on the customer's PC **except `appsettings.json`**. On the next
start the app backs up the database and upgrades it. With several tills, close the app on all of them first and start the
main PC first; every till must run the same version. The license stays (it's kept in `C:\ProgramData\UniPOS`).

**From a version before 2.10.0:** every till opens with the new touch register. Where a keyboard and mouse are used, choose
**Settings → Screen (this PC) → Register → List** on that till to get the earlier layout back.

## 4. Check before handing over (about 15 minutes)

What depends on the shop's own PC and devices can only be tested there. Sign in as admin and go through this once:

1. **Sign-in:** the first sign-in asks for a new admin password. Write it down for the owner.
2. **Settings → Printers:** choose the receipt printer and click **Test**; it prints a short slip. With a cash drawer,
   tick it and click **Test drawer**: the drawer opens (else try another *Drawer signal*).
3. **Settings → Backup:** set the backup folder (ideally another drive or a USB disk), click **Back up now**, then
   double-click the backup in the list: Explorer opens with the file.
4. **Cash drawer:** open a shift with a float.
5. **Register:** sell an item with options and a note for the kitchen, take **cash** with change. Check that the receipt
   prints, the drawer opens, and **each station prints its own ticket**. Do a second sale paid by **card**.
   With a customer display, check that the customer sees the items, the total and the change.
   **On a touch screen**, check with a finger: the cards and the order scroll, Windows' keyboard doesn't open when you tap a card
   or a number box, and a scanned can is added without tapping a box first.
6. **A printer that is off:** switch a kitchen printer off and sell something it makes. The till says the ticket didn't print;
   switch the printer on again and press **Print all waiting** on the **Kitchen tickets** page.
7. **Open order** (if used): seat a table or keep an order open, add a second round, print the bill, then pay it. Check the
   service charge is on it when people eat in. On another till, the order shows while it is open.
8. **Refunds:** refund one item of the first sale in cash.
9. **Sales history:** the sales are there, and the first shows the refund.
10. **Cash drawer:** count and close the shift; the Z report prints and the expected cash is right.
11. **Reports:** today's figures match the sales and the refund.
12. The test sales stay in the history and in today's report. To leave none, **delete** them in **Sales history** *before* step 10
    (only while their shift is open, and not once something was refunded).

Then show the staff where the user manual is: press your name → **User manual**. It opens in the language of the app. To print it,
use [the English one](docs/UniPOS-Manual-en.pdf) or [the Arabic one](docs/UniPOS-Manual-ar.pdf).

If anything fails, `%LocalAppData%\UniPOS\startup-errors.log` (start-up problems) and `slow-searches.log`
(slow searches) in the same folder help find out why (type `%LocalAppData%\UniPOS` in Explorer's address bar).

## 5. Online reports (optional, about 5 minutes)

The owner and managers see the shop's sales, profit, drawers and stock on their phone, from anywhere, even when the
shop PC is off. It costs nothing, needs no domain and no router setup, and runs on the **shop's own** free Cloudflare
account. Only licensed shops can turn it on.

1. **Cloudflare account:** with the owner, open https://dash.cloudflare.com/sign-up and create a free account with the
   shop's email. Confirm the email.
2. **API token:** in Cloudflare open **My Profile → API Tokens → Create Token → Create Custom Token** (Settings shows a
   button to open this page). Give it any name, and add these three permissions:
   - Account · **Workers Scripts** · Edit
   - Account · **D1** · Edit
   - Account · **Account Settings** · Read

   Then **Continue to summary → Create Token**, and copy the token. Cloudflare shows it only once.
3. **In the POS**, signed in as admin: **Settings → Online reports → Set up online reports**. Paste the token and click
   **Set up**. The POS:
   - creates the database
   - publishes the website
   - shows its link, like `https://unipos-reports.ramis-kitchen-4821.workers.dev`

   A brand-new address can take a few minutes to start working.
4. **On the owner's phone:** open the link and sign in with their **POS username and password**. In the browser menu,
   tap **Add to Home screen** so it opens like an app.
5. **Check:** make a sale. Within 5 minutes it appears under **Today** and **Sales**, and Settings shows
   *"✓ Last upload …"*.

Good to know:
- **Who can sign in:** active managers and admins. Cashiers can't.
- **Changes follow the POS** within 5 minutes: a new password, a removed account or a role change.
- **Lockout:** 5 wrong passwords lock that account on the website for 15 minutes.
- **Passwords:** the site is open to the internet, so give these accounts passwords of at least 8 characters.
- **Lost phone:** **Settings → Online reports → Sign out all devices**.
- **Freshness:** the numbers are up to 5 minutes behind and only update while a till has the POS open. When all tills
  are closed, the website shows the last numbers and *"Shop offline since …"*.
- **The token** is remembered (encrypted) only on the PC where it was pasted. That PC updates the website by itself when
  a POS update changes it. If that PC is replaced, use **Update website** or **Set up again** with a new token.
- **To stop:** untick *Send reports to the website*, or **Remove**. To delete the website itself, delete the
  `unipos-reports` Worker and D1 database in the Cloudflare dashboard.
- **If Chrome says the site is dangerous:** this is a known false alarm for new free `workers.dev` sites with a password
  box. Report it as a mistake, then use the Google verification code box in Settings → Online reports to verify the site
  in Google Search Console and request a review. The steps are in that box's hint and in `cloud/reports-worker/README.md`.
- **Free limits:** a shop uses only a few percent of Cloudflare's free daily limits, and the POS has its own daily caps.
  If a limit were ever reached, nothing is charged: sending pauses until midnight UTC and Settings says so.
- **What is sent:** report totals, the names of items, ingredients, tables and staff, the reasons typed for refunds and for items
  taken off orders, orders open now (by table or number), and drawer counts.
  **Never sent:** customer names or phone numbers, the names given to open orders, and passwords. For each account the POS
  sends only a one-way fingerprint of the password.
- **After an update** that changes what the website shows, the past days are sent again by themselves: it can take half an hour
  until all of them have the new figures.

## 6. Several tills sharing one database

The **main PC** keeps the database (SQL Server Express). Every **other till** gets only the POS and connects to the
main PC over the shop's network. All tills share the menu, stock, open orders, tables, sales, customers and users in real time.

### On the main PC (once)

1. **Let SQL Server accept network connections.**
   1. Open **SQL Server 2022 Configuration Manager** from the Start menu.
   2. Go to **SQL Server Network Configuration → Protocols for SQLEXPRESS → TCP/IP** and set it to **Enabled**.
   3. Double-click **TCP/IP**, open the **IP Addresses** tab and scroll to **IPAll**. Clear **TCP Dynamic Ports** (leave it empty) and set **TCP Port** to `1433`.
   4. In **SQL Server Services**, right-click **SQL Server (SQLEXPRESS)** and choose **Restart**.
2. **Open the firewall.** Run PowerShell **as administrator**:
   ```powershell
   New-NetFirewallRule -DisplayName "SQL Server (POS)" -Direction Inbound -Protocol TCP -LocalPort 1433 -Action Allow
   ```
3. **Create a login for the POS.** Windows sign-in doesn't work between shop PCs, so the tills use a SQL Server username and password.
   1. Install **SQL Server Management Studio** (free) and connect to `.\SQLEXPRESS`.
   2. Right-click the server, open **Properties → Security** and choose **SQL Server and Windows Authentication mode**.
   3. Restart the service as in step 1.
   4. Click **New Query** and run this, with your own strong password:
      ```sql
      CREATE LOGIN pos WITH PASSWORD = 'Shop#Strong2026', CHECK_POLICY = OFF;
      USE UniPOS;
      CREATE USER pos FOR LOGIN pos;
      ALTER ROLE db_owner ADD MEMBER pos;
      ```
4. **Give the main PC a fixed address.** In Command Prompt run `ipconfig` and note the **IPv4 Address** (for example
   `192.168.1.10`). In the router, reserve that address for this PC (DHCP reservation) so it never changes. Without a
   router reservation, use the PC's name instead (Settings → System → About).

### On each extra till

1. **Don't install SQL Server.** Copy the `publish` folder to `C:\UniPOS\`.
2. Open `appsettings.json` in Notepad and set the `"Pos"` connection to the main PC:
   ```json
   "Pos": "Server=192.168.1.10,1433;Database=UniPOS;User Id=pos;Password=Shop#Strong2026;TrustServerCertificate=True"
   ```
3. Start `UniPOS.exe` and sign in with the **same users** as on the main PC.
4. **License the till:** each PC needs its own key, because keys are tied to the PC. It starts a trial; send yourself its PC ID and make a key in License Maker.
5. **Set the till's own settings** in Settings: receipt printer, cash drawer, customer display, text size and font. If it can't reach
   a station's printer, or prints it elsewhere, choose the printer under **Kitchen and bar printers → Printer on this PC**.
   A till that shouldn't take online orders or ask "eat in or takeaway" can switch that off for itself under **Features**.

### Good to know

- **Shared settings:** store name, tax, LBP rate, currency of the prices, features, menu, station printers, customers and users are shared by every till. Receipt printer, drawer, screen and font are per PC.
- **Drawers:** each till has its own drawer and shift. Reports and sales history show every till together.
- **The main PC must stay on** while the other tills work. A **wired** network is more reliable than Wi-Fi.
- **Backups** are written to a folder on the **main PC**, whichever till starts them.
- **Online reports:** only one till sends to the website at a time; the tills arrange this between themselves.
- **Updates:** update every PC to the same version, **main PC first** (it upgrades the database).

### If a till can't connect

| What you see | What to check |
|---|---|
| The till waits, then says it can't reach the database | The main PC is on and on the same network; the IP in `appsettings.json` is right. On the till, `Test-NetConnection 192.168.1.10 -Port 1433` in PowerShell must say **True**. If it says False, redo steps 1 and 2 on the main PC. |
| "Login failed for user 'pos'" | Mixed mode (step 3) wasn't switched on, the SQL Server service wasn't restarted after it, or the password in `appsettings.json` doesn't match. |
| It worked, then stopped after the router restarted | The main PC got a new IP. Add the router reservation (step 4) and update `appsettings.json`. |

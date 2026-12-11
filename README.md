# Load Broker

**Download:** [railroadermods.com/mod/loadbroker](https://railroadermods.com/mod/loadbroker) (virus-scanned releases), or install and keep it updated with the [Switchyard mod manager](https://github.com/jamesplotts/switchyard).

Source: https://github.com/jamesplotts/loadbroker
Download: https://github.com/jamesplotts/loadbroker/releases
Mod Catalog: https://jamesplotts.github.io/railroader-mods/#mod=loadbroker

A Railroader 0.6 mod. Order a single carload straight from an interchange's price list.

On the **Locations** tab, an interchange's **Via Interchange** table lists what its suppliers ship and what a car of it costs. Load Broker puts a **+** button beside each row. Click it to order one car of that load:

- The listed price (load plus the $30 interchange handling) comes off the company balance straight away. The button is greyed out when you can't afford it. Hover it for the price and how many you already have on order.
- A fully loaded car from a connecting railroad comes in on that interchange within one to three days, on a regular interchange service. If the interchange is full, the order waits for the next service.
- When it arrives the car is **leased** to you: it counts as your equipment, so you can route it with **When Loaded** and **When Empty**, and its load shows in the **Loads** tab for work trains. You can't sell it.
- Once it's empty it goes back to its railroad: it's waybilled to the interchange it came in on, with no payment either way, and the next service takes it.

Pending orders are saved with the game. In multiplayer only the host can order.

If you also run [Anticipation](https://github.com/jamesplotts/anticipation) (0.1.2 or later), your orders show in its window under their interchange until the cars arrive. Neither mod needs the other.

## Install

Copy this folder (`LoadBroker.dll`, `0Harmony.dll`, `Info.json`) to `Documents\Railroader\Mods\LoadBroker\`. It's a DLL mod, so turn on **Preferences > Features > Experimental > Allow Unsafe DLL Mods** and restart, then enable it under **Mods** on the main menu.

## How it works

- A Harmony prefix on `InterchangedIndustryLoader.BuildTable` draws the game's table a little narrower with a column of buttons beside it.
- Each order is saved in the game's key-value store with a due time one to two days out. From then on, a prefix on `Interchange.ServeInterchange` puts it at the front of that interchange's orders (an inbound loaded car, no payment, tagged with the order's id) until its car arrives.
- When a car with that tag is on the railroad, the mod sets the car's `owned` flag, clears its waybill and notes its home interchange on the car. Without that, the interchange would take the foreign car away at its next service.
- Every couple of seconds the host checks leased cars. An empty one gets its `owned` flag cleared and a no-payment waybill to its home interchange.
- A prefix on the car window's sell field shows "Leased" instead of a sale option.

## Licence

MIT. Harmony (MIT) is included; see `LICENSE-Harmony.txt`.

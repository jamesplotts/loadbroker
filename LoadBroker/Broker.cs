using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Game;
using Game.State;
using KeyValue.Runtime;
using Model;
using Model.Ops;
using Model.Ops.Definition;
using Network;
using ValueType = KeyValue.Runtime.ValueType;

namespace LoadBroker
{
    // One carload bought from an interchange's price list and not yet on the railroad.
    internal sealed class Pending
    {
        public string id;          // also the order's tag, so the arriving car's waybill names it
        public string interchange; // Interchange.Identifier
        public string loader;      // InterchangedIndustryLoader.Identifier (the supplier row)
        public string load;        // Load.id
        public string filter;      // car types, as the price list shows them
        public double due;         // GameDateTime.TotalSeconds: the order joins the first service at or after this
        public int cost;
    }

    // Orders, arrivals and returns. Everything that changes the game runs on the host only.
    internal static class Broker
    {
        public const string TagPrefix = "loadbroker:";
        public const string ReturnTag = "loadbroker-return";
        public const string LeaseKey = "loadbroker";   // on a leased car: the interchange it goes home to
        private const string SaveKey = "loadbroker";   // in the game's key-value object: the pending list
        public const int Handling = 30;                // the game's interchange handling charge per car

        private static readonly Random Rng = new Random();

        public static bool IsHost => StateManager.IsHost;

        private static IKeyValueObject Game
        {
            get
            {
                try { return StateManager.Shared?.Storage?.GameKeyValueObject; }
                catch (Exception) { return null; }
            }
        }

        // ---- the price list ------------------------------------------------------------

        public static Interchange InterchangeFor(InterchangedIndustryLoader loader) =>
            loader?.Industry != null ? loader.Industry.GetComponentInChildren<Interchange>() : null;

        // The same figure the price list shows: one catalog car of the load plus handling.
        public static int Price(InterchangedIndustryLoader loader)
        {
            Load load = loader.load;
            float quantity = CarCapacityHelper.CatalogCarCapacity(loader.carTypeFilter, load);
            return InterchangePricing.CostForQuantity(load, quantity) + Handling;
        }

        public static bool CanOrder(InterchangedIndustryLoader loader, out string why)
        {
            why = null;
            StateManager state = StateManager.Shared;
            if (state == null || loader?.load == null || InterchangeFor(loader) == null)
            {
                why = "Not available.";
                return false;
            }
            if (!IsHost)
            {
                why = "Only the host can order through the Load Broker.";
                return false;
            }
            if (!loader.load.importable)
            {
                why = loader.load.description + " can't be shipped in from off the railroad.";
                return false;
            }
            Interchange interchange = InterchangeFor(loader);
            if (interchange.Disabled)
            {
                why = interchange.DisplayName + " is disabled.";
                return false;
            }
            if (!state.CanAfford(Price(loader)))
            {
                why = "Not enough money.";
                return false;
            }
            return true;
        }

        public static int CountPending(InterchangedIndustryLoader loader) =>
            Load().Count(p => p.loader == loader.Identifier && p.interchange == InterchangeFor(loader)?.Identifier);

        public static void Order(InterchangedIndustryLoader loader)
        {
            if (!CanOrder(loader, out string why))
            {
                Multiplayer.Broadcast("Load Broker: " + why);
                return;
            }
            Interchange interchange = InterchangeFor(loader);
            Load load = loader.load;
            int cost = Price(loader);
            GameDateTime now = TimeWeather.Now;
            // One to two days for the shipper and the connecting road, then the next service:
            // the car comes in one to three days from now.
            GameDateTime due = now.AddingDays(1f + (float)Rng.NextDouble());
            var pending = new Pending
            {
                id = TagPrefix + Guid.NewGuid().ToString("N").Substring(0, 12),
                interchange = interchange.Identifier,
                loader = loader.Identifier,
                load = load.id,
                filter = loader.carTypeFilter.ToString(),
                due = due.TotalSeconds,
                cost = cost,
            };
            StateManager.Shared.ApplyToBalance(-cost, loader.ledgerCategory, null,
                $"Load Broker: {load.description} from {loader.name}", 1, quiet: true);
            List<Pending> list = Load();
            list.Add(pending);
            Save(list);
            GameDateTime expected = interchange.GetServiceTimeAtOrAfter(due);
            string about = expected.IntervalString(now, GameDateTimeInterval.Style.RoughEstimate);
            Multiplayer.Broadcast($"Load Broker: ordered 1 car of {load.description} from {loader.name} for {cost:C0}. " +
                                  $"Expected at {interchange.DisplayName}: {expected} (about {about}).");
        }

        // ---- at each interchange service -------------------------------------------------

        // Called just before the interchange fills its orders. The game drops any order it
        // couldn't fill (interchange full), so each due order goes in again every service until
        // its car turns up. At the front, so the industries' own orders don't crowd it out.
        public static void AddDueOrders(Interchange interchange)
        {
            if (!IsHost)
                return;
            LeaseArrivals();
            double now = TimeWeather.Now.TotalSeconds;
            List<Pending> list = Load();
            int at = 0;
            foreach (Pending p in list)
            {
                if (p.interchange != interchange.Identifier || p.due > now)
                    continue;
                Load load = CarLoadLibrary.GetLoad(p.load);
                if (load == null)
                {
                    ModEntry.Log?.Warning($"LoadBroker: unknown load {p.load} on order {p.id}");
                    continue;
                }
                var criteria = new OrderCriteria(new CarTypeFilter(p.filter), load, empty: false);
                var order = new Order(criteria, OrderQuantity.CarCount(1), interchange, p.id, noPayment: true);
                interchange.Orders.Insert(at++, order);
            }
        }

        // ---- arrivals and returns (runner, every couple of seconds, and after services) ----

        // A broker car that has come in: lease it to the player so it stays (the interchange
        // takes away any foreign car waybilled to it) and can be routed like the player's own.
        public static void LeaseArrivals()
        {
            if (!IsHost || TrainController.Shared == null)
                return;
            List<Pending> list = null;
            foreach (Car car in TrainController.Shared.Cars)
            {
                if (car.IsInBardo || car.IsOwnedByPlayer)
                    continue;
                Waybill? waybill = car.GetWaybill(OpsController.Shared);
                if (!waybill.HasValue || waybill.Value.Tag == null || !waybill.Value.Tag.StartsWith(TagPrefix))
                    continue;
                list ??= Load();
                string tag = waybill.Value.Tag;
                Pending p = list.Find(x => x.id == tag);
                string home = p?.interchange ?? waybill.Value.Destination.Identifier;
                car.KeyValueObject[LeaseKey] = Value.String(home);
                car.KeyValueObject[Car.KeyOwned] = Value.Bool(true);
                car.SetWaybill(null);
                if (p != null)
                    list.Remove(p);
                string what = p != null ? CarLoadLibrary.GetLoad(p.load)?.description : null;
                string where = OpsController.Shared?.AllInterchanges?.FirstOrDefault(i => i.Identifier == home)?.DisplayName ?? "the interchange";
                Multiplayer.Broadcast($"Load Broker: {car.DisplayName}{(what != null ? " with " + what : "")} has arrived at {where}. " +
                                      "It's leased to you until it's empty.");
            }
            if (list != null)
                Save(list);
        }

        // A leased car that's empty goes back to its railroad: waybilled to its interchange
        // with no payment, where the next service takes it off the railroad.
        public static void ReturnEmpties()
        {
            if (!IsHost || TrainController.Shared == null)
                return;
            foreach (Car car in TrainController.Shared.Cars)
            {
                if (car.IsInBardo || !IsLeased(car) || !car.IsOwnedByPlayer || !IsEmpty(car))
                    continue;
                string home = car.KeyValueObject[LeaseKey].StringValue;
                Interchange interchange = OpsController.Shared?.AllInterchanges?.FirstOrDefault(i => i.Identifier == home)
                                          ?? OpsController.Shared?.EnabledInterchanges?.FirstOrDefault();
                if (interchange == null)
                    continue;
                car.KeyValueObject[Car.KeyOwned] = Value.Bool(false);
                car.KeyValueObject[LeaseKey] = Value.Null();
                car.SetWaybill(new Waybill(TimeWeather.Now, null, interchange, 0, completed: false, ReturnTag, 0));
                Multiplayer.Broadcast($"Load Broker: {car.DisplayName} is empty and goes back to its railroad. Take it to {interchange.DisplayName}.");
            }
        }

        public static bool IsLeased(Car car)
        {
            if (car?.KeyValueObject == null)
                return false;
            Value v = car.KeyValueObject[LeaseKey];
            return v.Type == ValueType.String && !string.IsNullOrEmpty(v.StringValue);
        }

        private static bool IsEmpty(Car car)
        {
            int slots = car.Definition?.LoadSlots?.Count ?? 0;
            for (int i = 0; i < slots; i++)
            {
                CarLoadInfo? info = car.GetLoadInfo(i);
                if (info.HasValue && info.Value.Quantity > 0.001f)
                    return false;
            }
            return true;
        }

        // ---- the saved list -----------------------------------------------------------------

        public static List<Pending> Load()
        {
            var list = new List<Pending>();
            IKeyValueObject game = Game;
            if (game == null)
                return list;
            Value saved = game[SaveKey];
            if (saved.Type != ValueType.Array)
                return list;
            foreach (Value v in saved.ArrayValue)
            {
                string id = v["id"].StringValue;
                if (string.IsNullOrEmpty(id))
                    continue;
                list.Add(new Pending
                {
                    id = id,
                    interchange = v["interchange"].StringValue,
                    loader = v["loader"].StringValue,
                    load = v["load"].StringValue,
                    filter = v["filter"].StringValue,
                    due = double.TryParse(v["due"].StringValue, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0,
                    cost = v["cost"].IntValue,
                });
            }
            return list;
        }

        private static void Save(List<Pending> list)
        {
            IKeyValueObject game = Game;
            if (game == null)
                return;
            game[SaveKey] = Value.Array(list.Select(p => Value.Dictionary(new Dictionary<string, Value>
            {
                ["id"] = Value.String(p.id),
                ["interchange"] = Value.String(p.interchange),
                ["loader"] = Value.String(p.loader),
                ["load"] = Value.String(p.load),
                ["filter"] = Value.String(p.filter),
                ["due"] = Value.String(p.due.ToString("R", CultureInfo.InvariantCulture)),   // a float loses seconds after ~194 days
                ["cost"] = Value.Int(p.cost),
            })).ToArray());
        }
    }
}

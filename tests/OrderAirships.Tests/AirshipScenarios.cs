using Atlas.XUnit;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace OrderAirships.Tests;

/// <summary>Balloons and airships on a real server: fuel, heat, lift, tether, mooring and the NPC autopilot.</summary>
[AtlasWorld]
public class AirshipScenarios : AtlasScenarioBase
{
    private const string Tethered = "orderairships:airship-tetheredballoon";
    private const string Balloon = "orderairships:airship-balloon";
    private const string Airship = "orderairships:airship-airship";
    private const string Warship = "orderairships:airship-warship";

    private IWorldAccessor W => World.Api.World;
    private static readonly Spots spots = new(spacing: 28, perRow: 5);
    private BlockPos FreeSpot() => spots.NextGround(W, World.Spawn).Up();

    private static bool watching;
    private async Task Watch()
    {
        if (watching) return;
        await World.JoinPlayer("skywatcher");
        watching = true;
    }

    private async Task<EntityAirship> Spawn(string code, BlockPos pos, bool builtOnSite = false)
    {
        await Watch();
        var ship = W.ClassRegistry.CreateEntity(W.GetEntityType(new AssetLocation(code)));
        ship.Pos.SetPos(pos.ToVec3d().Add(0.5, 0, 0.5));
        if (builtOnSite) ship.WatchedAttributes.SetBool(EntityAirship.BuiltOnSiteKey, true);
        W.SpawnEntity(ship);
        await World.Ticks(3);
        return (EntityAirship)ship;
    }

    private static IMountableSeat PilotSeat(EntityAirship ship) =>
        ship.GetBehavior<EntityBehaviorSeatable>().Seats.Single(s => s.Config.Controllable);

    /// <summary>
    /// Puts an NPC in the pilot seat. An NPC, not a test player: with a player at the controls the server leaves the
    /// moving to that player's client, and test players have none. This is also exactly the case the mod must handle
    /// for NPC crews (see NpcPilotPhysics).
    /// </summary>
    private async Task<IMountableSeat> Board(EntityAirship ship)
    {
        var type = W.EntityTypes.First(t => t.Class == "EntityAgent" && t.Code.Domain == "game");
        var npc = (EntityAgent)W.ClassRegistry.CreateEntity(type);
        npc.Pos.SetFrom(ship.Pos);
        W.SpawnEntity(npc);
        await World.Ticks(2);
        var seat = PilotSeat(ship);
        Assert.True(npc.TryMount(seat), $"{type.Code} could not sit down");
        await World.Ticks(2);
        return seat;
    }

    [AtlasScenario]
    public async Task A_placed_craft_has_a_full_burner_and_a_built_one_starts_empty()
    {
        var placed = await Spawn(Balloon, FreeSpot());
        Assert.Equal(placed.FuelCapacitySeconds, placed.FuelSeconds, 1);
        var built = await Spawn(Balloon, FreeSpot(), builtOnSite: true);
        Assert.Equal(0, built.FuelSeconds, 3);
    }

    [AtlasScenario]
    public async Task Charcoal_feeds_the_burner_and_stone_does_not()
    {
        var ship = await Spawn(Airship, FreeSpot(), builtOnSite: true);
        var charcoal = new DummySlot(new ItemStack(W.GetItem(new AssetLocation("game:charcoal")), 10));
        Assert.True(ship.IsBurnerFuel(charcoal.Itemstack), "charcoal should burn");
        Assert.Equal(3, ship.TryAddFuel(charcoal, 3));
        Assert.Equal(7, charcoal.StackSize);
        Assert.True(ship.FuelSeconds > 0);

        var stone = new DummySlot(new ItemStack(W.GetBlock(new AssetLocation("game:cobblestone-granite")), 4));
        Assert.Equal(0, ship.TryAddFuel(stone, 4));
        Assert.Equal(4, stone.StackSize);
    }

    [AtlasScenario]
    public async Task An_unmanned_balloon_stays_on_the_ground()
    {
        var ship = await Spawn(Balloon, FreeSpot());
        double y = ship.Pos.Y;
        await World.Ticks(120);
        Assert.InRange(ship.Pos.Y, y - 0.3, y + 0.3);
        Assert.Equal(0, ship.Heat, 3);
    }

    [AtlasScenario]
    public async Task Opening_the_burner_heats_the_envelope_and_the_balloon_climbs()
    {
        var ship = await Spawn(Balloon, FreeSpot());
        double y = ship.Pos.Y, fuel = ship.FuelSeconds;
        var seat = await Board(ship);
        seat.Controls.Jump = true;
        await World.Until(() => ship.Burner >= 0.99, 600);
        seat.Controls.Jump = false;

        await World.Until(() => ship.Pos.Y > y + 3, 3000);
        Assert.True(ship.Heat > ship.HeatToHover, $"heat {ship.Heat:0.00} should exceed what it needs to hover, {ship.HeatToHover:0.00}");
        Assert.True(ship.Pos.Y > y + 3, $"climbed only {ship.Pos.Y - y:0.0} blocks");
        Assert.True(ship.FuelSeconds < fuel, "burning used no fuel");
    }

    [AtlasScenario]
    public async Task With_an_empty_burner_nothing_heats()
    {
        var ship = await Spawn(Balloon, FreeSpot(), builtOnSite: true);
        var seat = await Board(ship);
        seat.Controls.Jump = true;
        await World.Ticks(120);
        seat.Controls.Jump = false;
        Assert.Equal(0, ship.Burner, 3);
        Assert.Equal(0, ship.Heat, 3);
    }

    [AtlasScenario]
    public async Task Passengers_and_cargo_count_as_load()
    {
        var ship = await Spawn(Tethered, FreeSpot());
        double empty = ship.LoadKg;
        await Board(ship);
        Assert.Equal(empty + 80, ship.LoadKg, 1);
        Assert.True(ship.HeatToHover < 1, "a tethered balloon must lift its pilot");
        Assert.True(ship.CeilingWithLoad > 30, $"ceiling with a pilot is only {ship.CeilingWithLoad:0}");
    }

    [AtlasScenario]
    public async Task Every_tier_can_lift_a_full_crew()
    {
        foreach (var code in new[] { Tethered, Balloon, Airship, Warship })
        {
            var ship = await Spawn(code, FreeSpot());
            int seats = ship.GetBehavior<EntityBehaviorSeatable>().Seats.Length;
            double full = ship.LoadKg + seats * 80;
            // Hover heat scales with load: with a full crew it must stay under 95% at spawn height
            double hoverFull = ship.HeatToHover * full / ship.LoadKg;
            Assert.True(hoverFull < 0.95, $"{code}: needs {hoverFull:0.00} heat to hover with {seats} aboard");
            ship.Die(EnumDespawnReason.Removed);
        }
    }

    [AtlasScenario]
    public async Task A_tethered_balloon_cannot_leave_its_rope()
    {
        var ship = await Spawn(Tethered, FreeSpot());
        var anchor = ship.TetherAnchor;
        Assert.NotNull(anchor);
        // Drag it well beyond the rope; the tether pulls it back within reach on the next ticks
        ship.Pos.SetPos(anchor!.AddCopy(ship.TetherLength + 15, 10, 0));
        await World.Ticks(20);
        Assert.True(ship.Pos.XYZ.DistanceTo(anchor) <= ship.TetherLength + 1.5,
            $"{ship.Pos.XYZ.DistanceTo(anchor):0.0} blocks from the anchor on a {ship.TetherLength} block rope");
    }

    [AtlasScenario]
    public async Task A_mast_moors_the_craft_and_breaking_it_lets_go()
    {
        var pos = FreeSpot();
        var ship = await Spawn(Airship, pos);
        var mast = pos.AddCopy(3, 0, 0);
        World.SetBlock("orderairships:mooringmast", mast);
        await World.Ticks(2);

        Assert.Null(ship.TryMoor(mast));
        Assert.Equal(mast, ship.MooredAt);
        Assert.False(ship.DismountBlocked());

        World.SetBlock("game:air", mast);
        await World.Ticks(5);
        Assert.Null(ship.MooredAt);
    }

    [AtlasScenario]
    public async Task A_mast_out_of_reach_refuses()
    {
        var pos = FreeSpot();
        var ship = await Spawn(Airship, pos);
        var mast = pos.AddCopy(14, 0, 0);
        World.SetBlock("orderairships:mooringmast", mast);
        await World.Ticks(2);
        Assert.Equal("orderairships:moor-toofar", ship.TryMoor(mast));
        Assert.Null(ship.MooredAt);
    }

    [AtlasScenario]
    public async Task The_autopilot_climbs_to_cruise_height_by_working_the_burner()
    {
        var ship = await Spawn(Balloon, FreeSpot());
        double y = ship.Pos.Y;
        var seat = await Board(ship);
        var target = ship.Pos.XYZ.AddCopy(200, 0, 0);
        for (int i = 0; i < 3000 && ship.Pos.Y < y + 8; i++)
        {
            AirshipAutopilot.Steer(ship, seat.Controls, target, y + 12);
            await World.Ticks(1);
        }
        Assert.True(ship.Pos.Y >= y + 8, $"autopilot climbed only {ship.Pos.Y - y:0.0} blocks (burner {ship.Burner:0.00}, heat {ship.Heat:0.00})");
    }

    [AtlasScenario]
    public async Task The_autopilot_flies_an_airship_toward_its_target()
    {
        var ship = await Spawn(Airship, FreeSpot());
        var start = ship.Pos.XYZ;
        var seat = await Board(ship);
        var target = start.AddCopy(-60, 0, 40); // upwind and to the side
        double startDist = start.HorizontalSquareDistanceTo(target);
        for (int i = 0; i < 4000; i++)
        {
            AirshipAutopilot.Steer(ship, seat.Controls, target, start.Y + 10);
            await World.Ticks(1);
            if (ship.Pos.XYZ.HorizontalSquareDistanceTo(target) < startDist * 0.5) break;
        }
        double now = ship.Pos.XYZ.HorizontalSquareDistanceTo(target);
        Assert.True(now < startDist * 0.5, $"still {Math.Sqrt(now):0} of {Math.Sqrt(startDist):0} blocks away (throttle {ship.Throttle:0.00}, height {ship.Pos.Y - start.Y:0.0})");
    }

    [AtlasScenario]
    public async Task The_autopilot_does_nothing_without_fuel()
    {
        var ship = await Spawn(Airship, FreeSpot(), builtOnSite: true);
        var seat = await Board(ship);
        var phase = AirshipAutopilot.Steer(ship, seat.Controls, ship.Pos.XYZ.AddCopy(100, 0, 0), ship.Pos.Y + 20);
        Assert.Equal(AirshipAutopilot.Phase.NoFuel, phase);
        Assert.False(seat.Controls.Jump || seat.Controls.Forward);
    }
}

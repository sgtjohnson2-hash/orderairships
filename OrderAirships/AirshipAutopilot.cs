using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace OrderAirships;

/// <summary>
/// Flies an airship by pressing the pilot seat's keys, exactly as a player would. Nothing is moved or refuelled
/// for free: if the burner is empty the craft comes down, if the wind is against a balloon it won't get there.
///
/// Use from any AI: put the NPC in the pilot seat (<c>npc.TryMount(seat)</c>), then every tick call
/// <see cref="Steer"/> with the seat's controls. Or give the NPC the <c>orderairships-pilot</c> AI task and set a
/// destination with <see cref="SetDestination"/>.
/// </summary>
public static class AirshipAutopilot
{
    public const string DestKey = "orderairshipsDest";

    public static void SetDestination(Entity pilot, Vec3d target, double cruiseAltitude)
    {
        var tree = new TreeAttribute();
        tree.SetDouble("x", target.X); tree.SetDouble("y", target.Y); tree.SetDouble("z", target.Z);
        tree.SetDouble("cruise", cruiseAltitude);
        pilot.WatchedAttributes[DestKey] = tree;
    }

    public static void ClearDestination(Entity pilot) => pilot.WatchedAttributes.RemoveAttribute(DestKey);

    public static bool TryGetDestination(Entity pilot, out Vec3d target, out double cruise)
    {
        var tree = pilot.WatchedAttributes.GetTreeAttribute(DestKey);
        target = tree == null ? new Vec3d() : new Vec3d(tree.GetDouble("x"), tree.GetDouble("y"), tree.GetDouble("z"));
        cruise = tree?.GetDouble("cruise") ?? 0;
        return tree != null;
    }

    /// <summary>What the autopilot is doing, for logs and AI decisions.</summary>
    public enum Phase { Climbing, Cruising, Descending, Landed, NoFuel, Moored }

    /// <summary>
    /// Sets the controls for one tick toward <paramref name="target"/>. Climbs to <paramref name="cruiseY"/>
    /// (absolute Y), flies there, then lets the envelope cool to land. Balloons without engines only manage height.
    /// </summary>
    public static Phase Steer(EntityAirship ship, EntityControls c, Vec3d target, double cruiseY)
    {
        c.Forward = c.Backward = c.Left = c.Right = c.Jump = c.Sprint = false;
        if (ship.MooredAt != null) return Phase.Moored;
        if (ship.FuelSeconds <= 0) return Phase.NoFuel;

        var pos = ship.Pos;
        double dx = target.X - pos.X, dz = target.Z - pos.Z;
        double horiz = Math.Sqrt(dx * dx + dz * dz);
        bool arrived = horiz < 6;

        // Height: aim for cruise, or the target's height (plus a little) when arrived
        double wantY = arrived ? target.Y + 0.5 : Math.Max(cruiseY, target.Y + 8);
        double hover = ship.HeatToHover;
        double wantHeat = GameMath.Clamp(hover + GameMath.Clamp((wantY - pos.Y) * 0.04, -0.25, 0.25), 0, 1);
        // The burner leads the heat; push it past the target a little so the slow envelope follows
        double wantBurner = GameMath.Clamp(wantHeat + (wantHeat - ship.Heat) * 2, 0, 1);
        if (ship.Burner < wantBurner - 0.03) c.Jump = true;
        else if (ship.Burner > wantBurner + 0.03 || (ship.Heat > wantHeat + 0.08 && ship.Burner <= 0.001)) c.Sprint = true;

        if (!ship.HasEngine)
        {
            if (arrived && ship.OnGround) return Phase.Landed;
            return pos.Y < wantY - 2 ? Phase.Climbing : arrived ? Phase.Descending : Phase.Cruising;
        }

        // Heading: forward = -ViewVector
        var view = pos.GetViewVector();
        double heading = Math.Atan2(-view.X, -view.Z);
        double wanted = Math.Atan2(dx, dz);
        double diff = GameMath.AngleRadDistance((float)heading, (float)wanted);
        if (!arrived)
        {
            if (diff > 0.08) c.Left = true;
            else if (diff < -0.08) c.Right = true;
        }

        // Throttle: full when lined up and far, ease off close in, none when arrived
        double wantThrottle = arrived ? 0 : Math.Abs(diff) > 1 ? 0.3 : GameMath.Clamp(horiz / 40, 0.3, 1);
        if (ship.Throttle < wantThrottle - 0.05) c.Forward = true;
        else if (ship.Throttle > wantThrottle + 0.05) c.Backward = true;

        if (arrived) return ship.OnGround ? Phase.Landed : Phase.Descending;
        return pos.Y < wantY - 2 ? Phase.Climbing : Phase.Cruising;
    }
}

/// <summary>
/// AI task: when this entity sits in the pilot seat of an airship and has a destination
/// (<see cref="AirshipAutopilot.SetDestination"/>), fly there. Clears the destination on landing.
/// </summary>
public class AiTaskAirshipPilot : AiTaskBase
{
    public AiTaskAirshipPilot(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig) { }

    EntityAirship? Ship => entity.MountedOn?.Entity as EntityAirship;
    bool IsPilot => entity.MountedOn is IMountableSeat seat && seat.CanControl;

    public override bool ShouldExecute() => Ship != null && IsPilot && AirshipAutopilot.TryGetDestination(entity, out _, out _);

    public override bool ContinueExecute(float dt)
    {
        var ship = Ship;
        if (ship == null || !IsPilot || entity.MountedOn == null) return false;
        if (!AirshipAutopilot.TryGetDestination(entity, out var target, out double cruise)) return false;
        var phase = AirshipAutopilot.Steer(ship, entity.MountedOn.Controls, target, cruise);
        if (phase == AirshipAutopilot.Phase.Landed) { AirshipAutopilot.ClearDestination(entity); return false; }
        return true;
    }

    public override void FinishExecute(bool cancelled)
    {
        base.FinishExecute(cancelled);
        var c = entity.MountedOn?.Controls;
        if (c != null) c.Forward = c.Backward = c.Left = c.Right = c.Jump = c.Sprint = false;
    }
}

using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace OrderAirships;

/// <summary>
/// Sete i flyet. Som vanilla-båtsetet, men Shift (stig av) virker ikke høyt oppe i lufta —
/// Shift ligger rett ved Ctrl (nesa ned), og et feiltrykk ville sendt piloten rett i bakken.
/// Bare tastetrykket sperres: død, teleport og utlogging går fortsatt via TryUnmount som vanlig.
/// </summary>
public class EntityFlyingMachineSeat : EntityBoatSeat
{
    long lastWarnMs;

    public EntityFlyingMachineSeat(IMountable mountable, string seatId, SeatConfig config) : base(mountable, seatId, config)
    {
        var vanilla = Controls.OnAction;
        Controls.OnAction = (EnumEntityAction action, bool on, ref EnumHandling handled) =>
        {
            if (action == EnumEntityAction.Sneak && on && Entity is IAircraft plane && plane.DismountBlocked())
            {
                Warn(plane);
                return;
            }
            vanilla(action, on, ref handled);
        };
    }

    /// <summary>
    /// Vanilla rideable seats only take players (EntityRideableSeat.CanMount). Aircraft crews can be NPCs, so any
    /// creature may take a free seat here; players still go through the vanilla checks.
    /// </summary>
    public override bool CanMount(EntityAgent entityAgent)
    {
        if (entityAgent is EntityPlayer) return base.CanMount(entityAgent);
        return Passenger == null || Passenger == entityAgent;
    }

    void Warn(IAircraft plane)
    {
        if ((plane as Vintagestory.API.Common.Entities.Entity)?.Api is not ICoreClientAPI capi || capi.World.Player?.Entity != Passenger) return;
        if (capi.World.ElapsedMilliseconds - lastWarnMs < 2000) return;
        lastWarnMs = capi.World.ElapsedMilliseconds;
        capi.TriggerIngameError(this, "flyingmachine-nodismount", Lang.Get("orderairships:nodismount-air"));
    }
}

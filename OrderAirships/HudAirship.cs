using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace OrderAirships;

/// <summary>Small instrument panel for whoever sits in an airship: burner, envelope heat, lift vs load, fuel, height.</summary>
public class HudAirship : HudElement
{
    long listenerId;
    string lastText = "";

    public HudAirship(ICoreClientAPI capi) : base(capi)
    {
        listenerId = capi.Event.RegisterGameTickListener(_ => Refresh(), 250);
    }

    public override string ToggleKeyCombinationCode => null!;
    public override bool Focusable => false;
    public override double InputOrder => 1;

    void Refresh()
    {
        var me = capi.World.Player?.Entity;
        if (me?.MountedOn?.Entity is not EntityAirship ship)
        {
            if (IsOpened()) TryClose();
            lastText = "";
            return;
        }
        string text = Lang.Get("orderairships:hud-burner", Pct(ship.BurnerSeenBy(me)), Pct(ship.HeatSeenBy(me)))
            + (ship.Venting ? "  " + Lang.Get("orderairships:hud-venting") : "") + "\n"
            + Lang.Get("orderairships:hud-lift", Math.Round(ship.LiftKg), Math.Round(ship.LoadKg)) + "\n"
            + Lang.Get("orderairships:hud-fuel", Math.Round(ship.FuelSeconds / 60.0, 1)) + "\n"
            + Lang.Get("orderairships:hud-height", Math.Round(ship.Pos.Y - capi.World.SeaLevel), Math.Round(ship.Pos.Motion.Y * 60, 1));
        if (ship.HasEngine) text += "\n" + Lang.Get("orderairships:hud-throttle", Pct(ship.ThrottleSeenBy(me)), Math.Round(ship.Pos.Motion.HorLength() * 60, 1));
        if (ship.MooredAt != null) text += "\n" + Lang.Get("orderairships:info-moored");
        else if (ship.Tethered) text += "\n" + Lang.Get("orderairships:info-tether", ship.TetherLength);

        if (text == lastText && IsOpened()) return;
        lastText = text;
        Compose(text);
        if (!IsOpened()) TryOpen();
    }

    static int Pct(double v) => (int)Math.Round(v * 100);

    void Compose(string text)
    {
        var font = CairoFont.WhiteSmallText();
        var textBounds = ElementBounds.Fixed(0, 0, 260, 110);
        var bg = ElementBounds.Fill.WithFixedPadding(8);
        bg.BothSizing = ElementSizing.FitToChildren;
        bg.WithChildren(textBounds);
        var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-10, 0);
        SingleComposer?.Dispose();
        SingleComposer = capi.Gui.CreateCompo("orderairships-hud", dialog)
            .AddShadedDialogBG(bg, false)
            .BeginChildElements(bg)
            .AddStaticText(text, font, textBounds)
            .EndChildElements()
            .Compose();
    }

    public override void Dispose()
    {
        capi.Event.UnregisterGameTickListener(listenerId);
        base.Dispose();
    }
}

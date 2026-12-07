namespace OrderAirships;

/// <summary>Anything a seat can be in that flies: the seat refuses Shift (dismount) while this says it is unsafe.</summary>
public interface IAircraft
{
    bool DismountBlocked();
}

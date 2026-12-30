namespace Melody.Core;

/// <summary>Optional shelf-Q compatibility based on original Melody measurements, not a firmware guarantee.</summary>
public static class QDisplay
{
    public static double ToDisplay(double deviceQ, int filter, bool equalizerApo) => equalizerApo && filter is 1 or 2 ? deviceQ / Math.Sqrt(2) : deviceQ;
    public static double ToDevice(double displayedQ, int filter, bool equalizerApo) => Math.Round(equalizerApo && filter is 1 or 2 ? displayedQ * Math.Sqrt(2) : displayedQ, 2, MidpointRounding.AwayFromZero);
}

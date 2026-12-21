using System.ComponentModel;

namespace EscortPlane2024;

internal sealed class FormationOffsetSlider : TrackBar
{
    public FormationOffsetSlider(Orientation orientation, string name)
    {
        Orientation = orientation;
        AccessibleName = name;
        Minimum = -80;
        Maximum = 80;
        SmallChange = LargeChange = 1;
        TickStyle = TickStyle.None;
        AutoSize = false;
        Size = orientation == Orientation.Vertical ? new(28, 76) : new(170, 26);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Feet
    {
        get => FeetForStep(Orientation == Orientation.Vertical ? -Value : Value);
        set
        {
            var step = StepForFeet(value);
            Value = Orientation == Orientation.Vertical ? -step : step;
        }
    }

    internal static int FeetForStep(int step)
    {
        var magnitude = Math.Clamp(Math.Abs(step), 0, 80);
        var feet = magnitude <= 50 ? magnitude * 10 : 500 + (magnitude - 50) * 50;
        return Math.Sign(step) * feet;
    }

    internal static int StepForFeet(double feet)
    {
        var magnitude = Math.Min(Math.Abs(feet), 2000);
        var step = magnitude <= 500 ? magnitude / 10 : 50 + (magnitude - 500) / 50;
        return Math.Sign(feet) * (int)Math.Round(step, MidpointRounding.AwayFromZero);
    }

    public void RestoreNm(double nauticalMiles) => Feet = FeetForStep(StepForFeet(nauticalMiles * FormationGeometry.FeetPerNm));
}

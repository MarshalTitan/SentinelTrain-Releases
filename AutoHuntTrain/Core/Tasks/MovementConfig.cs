namespace AutoHuntTrain.Core.Tasks;

[Flags]
internal enum MovementOptions { None = 0, Mount = 1, Fly = 2 }

[Flags]
internal enum UiSkipOptions { None = 0, Talk = 1 }

internal readonly record struct MovementConfig(MovementOptions Movement, float? Tolerance)
{
    public static MovementConfig Default => new(MovementOptions.None, null);
    public static MovementConfig Everything => new(MovementOptions.Fly | MovementOptions.Mount, null);
    public MovementConfig WithOptions(MovementOptions movement) => this with { Movement = movement };
    public MovementConfig WithTolerance(float tolerance) => this with { Tolerance = tolerance };
}

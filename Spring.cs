namespace Divi;

/// <summary>
/// One animated number that moves like a damped spring. Changing the target
/// mid-flight keeps the current speed, so interrupted animations stay smooth.
/// </summary>
public sealed class Spring
{
    private const double Step = 1.0 / 240;

    private readonly double _stiffness;
    private readonly double _damping;
    private double _velocity;

    /// <param name="value">Starting value.</param>
    /// <param name="response">Roughly how long one swing takes, in seconds.</param>
    /// <param name="bounce">0 = no overshoot, towards 1 = very bouncy.</param>
    public Spring(double value, double response, double bounce)
    {
        Value = Target = value;
        double omega = 2 * Math.PI / response;
        _stiffness = omega * omega;
        _damping = 2 * (1 - bounce) * omega;
    }

    public double Value { get; private set; }
    public double Target { get; set; }

    public bool Settled => IsWithin(0.05);

    private bool IsWithin(double closeness) => Math.Abs(Target - Value) < closeness && Math.Abs(_velocity) < closeness * 10;

    /// <summary>A push, in units per second.</summary>
    public void Kick(double speed) => _velocity += speed;

    public void SnapTo(double value)
    {
        Target = value;
        Snap();
    }

    public void Snap()
    {
        Value = Target;
        _velocity = 0;
    }

    /// <param name="closeness">How near the target counts as arrived.</param>
    public void Advance(double seconds, double closeness = 0.05)
    {
        while (seconds > 0)
        {
            double dt = Math.Min(seconds, Step);
            _velocity += ((Target - Value) * _stiffness - _velocity * _damping) * dt;
            Value += _velocity * dt;
            seconds -= dt;
        }
        if (IsWithin(closeness)) Snap();
    }
}

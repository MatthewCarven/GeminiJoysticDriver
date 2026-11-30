using JoystickMouse.Core.Input;

namespace JoystickMouse.Core.Calibration;

public sealed class AxisCalibration
{
    public int AxisIndex { get; set; }
    public float Center { get; set; } = 0f;
    public float Min { get; set; } = -1f;
    public float Max { get; set; } = 1f;
    public bool Inverted { get; set; }

    public double Normalize(float raw)
    {
        double normalized;
        if (raw >= Center)
        {
            double span = Math.Max(0.05, Max - Center);
            normalized = (raw - Center) / span;
        }
        else
        {
            double span = Math.Max(0.05, Center - Min);
            normalized = (raw - Center) / span;
        }

        normalized = Math.Clamp(normalized, -1.0, 1.0);
        return Inverted ? -normalized : normalized;
    }
}

public sealed class StickCalibration
{
    public bool Enabled { get; set; } = true;
    public AxisCalibration X { get; set; } = new() { AxisIndex = 0 };
    public AxisCalibration Y { get; set; } = new() { AxisIndex = 1 };
    public float Deadzone { get; set; } = 0.14f;
    public float OuterDeadzone { get; set; } = 0.96f;
    public float ResponseExponent { get; set; } = 2.0f;

    /// <summary>
    /// Returns calibrated linear vector (-1..1, -1..1) after radial deadzone, without response curve.
    /// Ideal for 3x3 sector detection.
    /// </summary>
    public Vector2D EvaluateLinear(RawControllerSnapshot snapshot)
    {
        if (!Enabled) return Vector2D.Zero;
        if (X.AxisIndex < 0 || X.AxisIndex >= snapshot.Axes.Length) return Vector2D.Zero;
        if (Y.AxisIndex < 0 || Y.AxisIndex >= snapshot.Axes.Length) return Vector2D.Zero;

        double nx = X.Normalize(snapshot.Axes[X.AxisIndex]);
        double ny = Y.Normalize(snapshot.Axes[Y.AxisIndex]);

        double mag = Math.Sqrt(nx * nx + ny * ny);
        if (mag <= Deadzone) return Vector2D.Zero;

        double usableSpan = Math.Max(0.05, OuterDeadzone - Deadzone);
        double scaledMag = Math.Clamp((mag - Deadzone) / usableSpan, 0.0, 1.0);

        double factor = scaledMag / mag;
        return new Vector2D(nx * factor, ny * factor);
    }

    /// <summary>
    /// Returns calibrated vector with non-linear response curve applied.
    /// Ideal for analog cursor velocity and smooth scrolling.
    /// </summary>
    public Vector2D EvaluateCurved(RawControllerSnapshot snapshot)
    {
        var linear = EvaluateLinear(snapshot);
        double mag = linear.Length;
        if (mag <= 0.0001) return Vector2D.Zero;

        double curvedMag = Math.Pow(mag, Math.Clamp(ResponseExponent, 1.0f, 4.0f));
        double scale = curvedMag / mag;
        return new Vector2D(linear.X * scale, linear.Y * scale);
    }
}

public enum CalibrationPhase
{
    Idle,
    SamplingCenter,
    SamplingRange,
    Completed
}

/// <summary>
/// Interactive two-step calibration helper for any stick (Xbox, PS, or generic USB).
/// Step 1: Let stick rest at center. Step 2: Move stick in a full circle (push Right first or full circle).
/// </summary>
public sealed class StickCalibrationSession
{
    public CalibrationPhase Phase { get; private set; } = CalibrationPhase.Idle;

    private float[] _centerSums = [];
    private int _centerSamples;
    private float[] _centers = [];
    private float[] _mins = [];
    private float[] _maxs = [];

    public void Start(int axisCount)
    {
        _centerSums = new float[axisCount];
        _centerSamples = 0;
        _centers = new float[axisCount];
        _mins = new float[axisCount];
        _maxs = new float[axisCount];
        Phase = CalibrationPhase.SamplingCenter;
    }

    public void FeedSample(RawControllerSnapshot snapshot)
    {
        if (Phase == CalibrationPhase.SamplingCenter)
        {
            int len = Math.Min(_centerSums.Length, snapshot.Axes.Length);
            for (int i = 0; i < len; i++)
                _centerSums[i] += snapshot.Axes[i];
            _centerSamples++;
        }
        else if (Phase == CalibrationPhase.SamplingRange)
        {
            int len = Math.Min(_mins.Length, snapshot.Axes.Length);
            for (int i = 0; i < len; i++)
            {
                float v = snapshot.Axes[i];
                if (v < _mins[i]) _mins[i] = v;
                if (v > _maxs[i]) _maxs[i] = v;
            }
        }
    }

    public void AdvanceToRangeSampling()
    {
        if (Phase != CalibrationPhase.SamplingCenter) return;

        for (int i = 0; i < _centers.Length; i++)
        {
            float avg = _centerSamples > 0 ? _centerSums[i] / _centerSamples : 0f;
            _centers[i] = avg;
            _mins[i] = avg;
            _maxs[i] = avg;
        }
        Phase = CalibrationPhase.SamplingRange;
    }

    /// <summary>
    /// Finalizes calibration by selecting the two axes with the largest observed range.
    /// If explicit axis indices are provided, updates their center/min/max directly.
    /// </summary>
    public bool TryComplete(StickCalibration target, int? explicitAxisX = null, int? explicitAxisY = null)
    {
        if (Phase != CalibrationPhase.SamplingRange) return false;

        int axX, axY;
        if (explicitAxisX.HasValue && explicitAxisY.HasValue)
        {
            axX = explicitAxisX.Value;
            axY = explicitAxisY.Value;
        }
        else
        {
            var ranked = Enumerable.Range(0, _centers.Length)
                .Select(i => (Index: i, Span: _maxs[i] - _mins[i]))
                .Where(a => a.Span >= 0.35f)
                .OrderByDescending(a => a.Span)
                .Take(2)
                .OrderBy(a => a.Index) // Lower axis index is conventionally X, higher is Y
                .ToList();

            if (ranked.Count < 2)
                return false;

            axX = ranked[0].Index;
            axY = ranked[1].Index;
        }

        if (axX < 0 || axX >= _centers.Length || axY < 0 || axY >= _centers.Length)
            return false;

        target.Enabled = true;
        target.X.AxisIndex = axX;
        target.X.Center = _centers[axX];
        target.X.Min = Math.Min(_mins[axX], _centers[axX] - 0.1f);
        target.X.Max = Math.Max(_maxs[axX], _centers[axX] + 0.1f);

        target.Y.AxisIndex = axY;
        target.Y.Center = _centers[axY];
        target.Y.Min = Math.Min(_mins[axY], _centers[axY] - 0.1f);
        target.Y.Max = Math.Max(_maxs[axY], _centers[axY] + 0.1f);

        Phase = CalibrationPhase.Completed;
        return true;
    }

    public void Cancel() => Phase = CalibrationPhase.Idle;
}

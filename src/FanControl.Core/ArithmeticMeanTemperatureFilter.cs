namespace FanControl.Core;

internal interface ITemperatureFilter
{
    double FilterTemperature(double temperature);
}

/// <summary>Port of NBFC's moving average over the last <c>timespan</c> ms of samples (default 6 s).</summary>
internal sealed class ArithmeticMeanTemperatureFilter : ITemperatureFilter
{
    private readonly int _maxSize;
    private readonly Queue<double> _queue;
    private double _sum;

    public ArithmeticMeanTemperatureFilter(int pollInterval, int timespan = 6000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pollInterval);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timespan);

        _maxSize = (int)Math.Ceiling((double)timespan / pollInterval);
        _queue = new Queue<double>(_maxSize);
    }

    public double FilterTemperature(double temperature)
    {
        if (_queue.Count >= _maxSize)
            _sum -= _queue.Dequeue();

        _queue.Enqueue(temperature);
        _sum += temperature;
        return _sum / _queue.Count;
    }
}

namespace Rewire.Worker;

public sealed class DeliveryControl
{
    private int _paused;

    public bool IsPaused => Volatile.Read(ref _paused) != 0;

    public void Pause() => Interlocked.Exchange(ref _paused, 1);

    public void Resume() => Interlocked.Exchange(ref _paused, 0);
}

namespace Rewire.Worker;

public sealed class IngressControl
{
    private readonly object _sync = new();
    private bool _paused;
    private bool _drainActive;
    private int _activeIngress;
    private TaskCompletionSource<bool>? _ingressQuiesced;
    private TaskCompletionSource<bool>? _drainCompleted;

    public bool IsPaused
    {
        get
        {
            lock (_sync)
            {
                return _paused;
            }
        }
    }

    public bool IsDrainActive
    {
        get
        {
            lock (_sync)
            {
                return _drainActive;
            }
        }
    }

    public void Pause()
    {
        lock (_sync)
        {
            _paused = true;
        }
    }

    public bool Resume()
    {
        lock (_sync)
        {
            if (_drainActive)
            {
                return false;
            }

            _paused = false;
            return true;
        }
    }

    public IDisposable? TryAcquireIngress()
    {
        lock (_sync)
        {
            if (_paused)
            {
                return null;
            }

            if (_activeIngress == 0)
            {
                _ingressQuiesced = CreateSignal();
            }

            _activeIngress++;
            return new IngressAdmission(this);
        }
    }

    public async ValueTask<IDisposable> BeginDrainAsync(
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task? previousDrain;
            Task? ingressQuiesced;

            lock (_sync)
            {
                if (_drainActive)
                {
                    previousDrain = _drainCompleted?.Task
                        ?? throw new InvalidOperationException("The active drain has no completion signal.");
                    ingressQuiesced = null;
                }
                else
                {
                    _drainActive = true;
                    _paused = true;
                    _drainCompleted = CreateSignal();
                    previousDrain = null;
                    ingressQuiesced = _activeIngress == 0
                        ? null
                        : _ingressQuiesced?.Task
                            ?? throw new InvalidOperationException("Active ingress has no quiescence signal.");
                }
            }

            if (previousDrain is not null)
            {
                await previousDrain.WaitAsync(cancellationToken);
                continue;
            }

            try
            {
                if (ingressQuiesced is not null)
                {
                    await ingressQuiesced.WaitAsync(cancellationToken);
                }

                return new DrainOperation(this);
            }
            catch
            {
                CompleteDrain();
                throw;
            }
        }
    }

    private static TaskCompletionSource<bool> CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void ReleaseIngress()
    {
        TaskCompletionSource<bool>? ingressQuiesced = null;

        lock (_sync)
        {
            if (_activeIngress <= 0)
            {
                throw new InvalidOperationException("Ingress admission count cannot be negative.");
            }

            _activeIngress--;
            if (_activeIngress == 0)
            {
                ingressQuiesced = _ingressQuiesced;
                _ingressQuiesced = null;
            }
        }

        ingressQuiesced?.TrySetResult(true);
    }

    private void CompleteDrain()
    {
        TaskCompletionSource<bool>? drainCompleted;

        lock (_sync)
        {
            if (!_drainActive)
            {
                return;
            }

            _drainActive = false;
            drainCompleted = _drainCompleted;
            _drainCompleted = null;
        }

        drainCompleted?.TrySetResult(true);
    }

    private sealed class IngressAdmission : IDisposable
    {
        private IngressControl? _owner;

        public IngressAdmission(IngressControl owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.ReleaseIngress();
        }
    }

    private sealed class DrainOperation : IDisposable
    {
        private IngressControl? _owner;

        public DrainOperation(IngressControl owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.CompleteDrain();
        }
    }
}

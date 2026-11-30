using System.Collections.Concurrent;

namespace NorthglassOnboarding.Application.Coordination;

/// <summary>
/// Lets a reviewer's cancel reach a run that is executing in the background.
/// The request to
/// cancel is also stored on the run, so a run that has not started yet is
/// interrupted when the
/// background service picks it up.
/// </summary>
public sealed class CoordinatorRunSignals
{
    private readonly ConcurrentDictionary<Guid, RunLease> _running = new();

    public RunLease Begin(Guid runId,
        CancellationToken stoppingToken)
    {
        var lease = new RunLease(this,
            runId,
            stoppingToken);
        if (!_running.TryAdd(runId,
            lease))
        {
            lease.Dispose();
            throw new InvalidOperationException($"Coordinator run {runId} is already executing.");
        }

        return lease;
    }

    /// <summary>Signals a run that is executing now. Returns false when it is
    /// not executing in this process.</summary>
    public bool Cancel(Guid runId,
        string cancelledBy)
    {
        if (!_running.TryGetValue(runId,
            out var lease))
        {
            return false;
        }

        lease.Cancel(cancelledBy);
        return true;
    }

    public sealed class RunLease : IDisposable
    {
        private readonly CoordinatorRunSignals _owner;
        private readonly Guid _runId;
        private readonly CancellationTokenSource _source;
        private readonly Lock _gate = new();
        private bool _disposed;

        internal RunLease(CoordinatorRunSignals owner,
            Guid runId,
            CancellationToken stoppingToken)
        {
            _owner = owner;
            _runId = runId;
            _source = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        }

        public CancellationToken Token => _source.Token;

        /// <summary>Who cancelled the run, when a person did.</summary>
        public string? CancelledBy { get; private set; }

        internal void Cancel(string cancelledBy)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                CancelledBy = cancelledBy;
                _source.Cancel();
            }
        }

        public void Dispose()
        {
            _owner._running.TryRemove(new KeyValuePair<Guid, RunLease>(_runId,
                this));

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _source.Dispose();
            }
        }
    }
}

using System.Threading.Channels;
using Drift.Coordinator.Client.Models;

namespace Drift.Cli.Commands.Scan.Interactive;

/// <summary>Polls coordinator health and makes the latest status change available to the UI.</summary>
internal sealed class CoordinatorStatusMonitor(
  Func<CancellationToken, Task<CoordinatorStatus>> getStatus,
  TimeSpan? pollInterval = null
) : IAsyncDisposable {
  private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds( 2 );
  // The UI needs the latest status, not every transition that occurred since its last render.
  private readonly Channel<EnvironmentStatus> _updates = Channel.CreateBounded<EnvironmentStatus>(
    new BoundedChannelOptions( 1 ) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true }
  );
  private CancellationTokenSource? _cancellation;
  private Task? _pollTask;

  internal void Start( CancellationToken cancellationToken ) {
    if ( _pollTask is not null ) {
      throw new InvalidOperationException( "Coordinator status monitoring has already started." );
    }

    _cancellation = CancellationTokenSource.CreateLinkedTokenSource( cancellationToken );
    var token = _cancellation.Token;
    _pollTask = Task.Run( () => PollAsync( token ), CancellationToken.None );
  }

  internal Task<EnvironmentStatus> NextUpdateAsync( CancellationToken cancellationToken ) =>
    _updates.Reader.ReadAsync( cancellationToken ).AsTask();

  public async ValueTask DisposeAsync() {
    if ( _cancellation is null ) {
      return;
    }

    try {
      await _cancellation.CancelAsync();
      await _pollTask!;
    }
    finally {
      _cancellation.Dispose();
      _cancellation = null;
    }
  }

  private async Task PollAsync( CancellationToken cancellationToken ) {
    var previous = EnvironmentStatus.Checking;
    try {
      while ( !cancellationToken.IsCancellationRequested ) {
        var status = await ProbeAsync( cancellationToken );
        cancellationToken.ThrowIfCancellationRequested();
        if ( status != previous ) {
          _updates.Writer.TryWrite( status );
          previous = status;
        }

        await Task.Delay( pollInterval ?? TimeSpan.FromSeconds( 5 ), cancellationToken );
      }
    }
    catch ( OperationCanceledException ) when ( cancellationToken.IsCancellationRequested ) {
      // Stopping the monitor cancels an in-flight probe or polling delay.
    }
    catch ( Exception exception ) {
      _updates.Writer.TryComplete( exception );
      throw;
    }
    finally {
      _updates.Writer.TryComplete();
    }
  }

  internal async Task<EnvironmentStatus> ProbeAsync( CancellationToken cancellationToken ) {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource( cancellationToken );
    timeout.CancelAfter( ProbeTimeout );
    try {
      var status = await getStatus( timeout.Token );
      return status.Status switch {
        CoordinatorServiceStatus.Ready => EnvironmentStatus.Ready,
        CoordinatorServiceStatus.SpecMissing => EnvironmentStatus.SpecMissing,
        _ => EnvironmentStatus.Checking
      };
    }
    catch ( OperationCanceledException ) when ( !cancellationToken.IsCancellationRequested ) {
      return EnvironmentStatus.Unavailable;
    }
    catch ( Exception exception ) when ( exception is HttpRequestException or IOException or InvalidOperationException ) {
      cancellationToken.ThrowIfCancellationRequested();
      return EnvironmentStatus.Unavailable;
    }
  }
}

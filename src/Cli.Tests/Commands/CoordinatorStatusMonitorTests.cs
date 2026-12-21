using System.Threading.Channels;
using Drift.Cli.Commands.Scan.Interactive;
using Drift.Coordinator.Client.Models;

namespace Drift.Cli.Tests.Commands;

internal sealed class CoordinatorStatusMonitorTests {
  [TestCase( CoordinatorServiceStatus.Ready, EnvironmentStatus.Ready )]
  [TestCase( CoordinatorServiceStatus.SpecMissing, EnvironmentStatus.SpecMissing )]
  [TestCase( (CoordinatorServiceStatus) 999, EnvironmentStatus.Checking )]
  public async Task ProbeAsync_MapsCoordinatorStatus(
    CoordinatorServiceStatus coordinatorStatus,
    EnvironmentStatus expected
  ) {
    var monitor = new CoordinatorStatusMonitor( _ => Task.FromResult( new CoordinatorStatus( coordinatorStatus ) ) );

    Assert.That( await monitor.ProbeAsync( CancellationToken.None ), Is.EqualTo( expected ) );
  }

  [Test]
  public async Task ProbeAsync_TracksFailureAndRecovery() {
    var available = false;
    var monitor = new CoordinatorStatusMonitor( _ => available
      ? Task.FromResult( new CoordinatorStatus( CoordinatorServiceStatus.Ready ) )
      : Task.FromException<CoordinatorStatus>( new HttpRequestException( "unreachable" ) )
    );

    var unavailable = await monitor.ProbeAsync( CancellationToken.None );
    available = true;
    var recovered = await monitor.ProbeAsync( CancellationToken.None );

    Assert.That( unavailable, Is.EqualTo( EnvironmentStatus.Unavailable ) );
    Assert.That( recovered, Is.EqualTo( EnvironmentStatus.Ready ) );
  }

  [Test]
  public async Task ProbeAsync_ReportsTimeoutAsUnavailable() {
    var monitor =
      new CoordinatorStatusMonitor( _ => Task.FromException<CoordinatorStatus>( new TaskCanceledException() ) );

    Assert.That( await monitor.ProbeAsync( CancellationToken.None ), Is.EqualTo( EnvironmentStatus.Unavailable ) );
  }

  [Test]
  public void ProbeAsync_PropagatesCancellation() {
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    var monitor = new CoordinatorStatusMonitor( token => Task.FromCanceled<CoordinatorStatus>( token ) );

    Assert.ThrowsAsync<TaskCanceledException>( async () => await monitor.ProbeAsync( cancellation.Token ) );
  }

  [Test]
  public void ProbeAsync_PrioritizesCancellationWhenRequestAlsoFails() {
    using var cancellation = new CancellationTokenSource();
    var monitor = new CoordinatorStatusMonitor( _ => {
      cancellation.Cancel();
      return Task.FromException<CoordinatorStatus>( new HttpRequestException( "connection closed" ) );
    } );

    Assert.ThrowsAsync<OperationCanceledException>( async () => await monitor.ProbeAsync( cancellation.Token ) );
  }

  [Test]
  public async Task Monitor_PublishesChangesAndIgnoresUnchangedStatus() {
    var probes = Channel.CreateUnbounded<TaskCompletionSource<CoordinatorStatus>>();
    await using var monitor = new CoordinatorStatusMonitor(
      token => {
        var response = new TaskCompletionSource<CoordinatorStatus>( TaskCreationOptions.RunContinuationsAsynchronously );
        probes.Writer.TryWrite( response );
        return response.Task.WaitAsync( token );
      },
      TimeSpan.Zero
    );

    monitor.Start( CancellationToken.None );
    var probe = await ReadAsync( probes );
    probe.SetResult( new CoordinatorStatus( CoordinatorServiceStatus.Ready ) );
    Assert.That( await NextUpdateAsync( monitor ), Is.EqualTo( EnvironmentStatus.Ready ) );

    probe = await ReadAsync( probes );
    probe.SetResult( new CoordinatorStatus( CoordinatorServiceStatus.Ready ) );
    probe = await ReadAsync( probes );
    var nextUpdate = monitor.NextUpdateAsync( CancellationToken.None );
    Assert.That( nextUpdate.IsCompleted, Is.False, "An unchanged status should not signal an update." );
    probe.SetException( new HttpRequestException( "unreachable" ) );
    Assert.That( await nextUpdate.WaitAsync( TimeSpan.FromSeconds( 5 ) ), Is.EqualTo( EnvironmentStatus.Unavailable ) );

    probe = await ReadAsync( probes );
    probe.SetResult( new CoordinatorStatus( CoordinatorServiceStatus.Ready ) );
    Assert.That( await NextUpdateAsync( monitor ), Is.EqualTo( EnvironmentStatus.Ready ) );
  }

  [Test]
  public async Task Monitor_OnlyKeepsLatestPendingUpdate() {
    var probes = Channel.CreateUnbounded<TaskCompletionSource<CoordinatorStatus>>();
    await using var monitor = new CoordinatorStatusMonitor(
      token => {
        var response = new TaskCompletionSource<CoordinatorStatus>( TaskCreationOptions.RunContinuationsAsynchronously );
        probes.Writer.TryWrite( response );
        return response.Task.WaitAsync( token );
      },
      TimeSpan.Zero
    );

    monitor.Start( CancellationToken.None );
    ( await ReadAsync( probes ) ).SetResult( new CoordinatorStatus( CoordinatorServiceStatus.Ready ) );
    ( await ReadAsync( probes ) ).SetException( new HttpRequestException( "unreachable" ) );
    ( await ReadAsync( probes ) ).SetResult( new CoordinatorStatus( CoordinatorServiceStatus.SpecMissing ) );
    await ReadAsync( probes ); // The previous status has been published before this probe starts.

    Assert.That( await NextUpdateAsync( monitor ), Is.EqualTo( EnvironmentStatus.SpecMissing ) );
  }

  [Test]
  public async Task DisposeAsync_CancelsInFlightProbe() {
    var probeStarted = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    var response = new TaskCompletionSource<CoordinatorStatus>( TaskCreationOptions.RunContinuationsAsynchronously );
    var monitor = new CoordinatorStatusMonitor( token => {
      probeStarted.SetResult();
      return response.Task.WaitAsync( token );
    } );

    monitor.Start( CancellationToken.None );
    var nextUpdate = monitor.NextUpdateAsync( CancellationToken.None );
    await probeStarted.Task.WaitAsync( TimeSpan.FromSeconds( 5 ) );
    await monitor.DisposeAsync();

    Assert.ThrowsAsync<ChannelClosedException>( async () => await nextUpdate.WaitAsync( TimeSpan.FromSeconds( 5 ) ) );
    Assert.Throws<InvalidOperationException>( () => monitor.Start( CancellationToken.None ) );
  }

  [Test]
  public async Task DisposeAsync_CancelsPollingDelay() {
    var monitor = new CoordinatorStatusMonitor(
      _ => Task.FromResult( new CoordinatorStatus( CoordinatorServiceStatus.Ready ) ),
      TimeSpan.FromHours( 1 )
    );

    monitor.Start( CancellationToken.None );
    Assert.Throws<InvalidOperationException>( () => monitor.Start( CancellationToken.None ) );
    Assert.That( await NextUpdateAsync( monitor ), Is.EqualTo( EnvironmentStatus.Ready ) );
    var nextUpdate = monitor.NextUpdateAsync( CancellationToken.None );
    await monitor.DisposeAsync();
    await monitor.DisposeAsync();

    Assert.ThrowsAsync<ChannelClosedException>( async () => await nextUpdate.WaitAsync( TimeSpan.FromSeconds( 5 ) ) );
  }

  [Test]
  public async Task UnexpectedFailure_IsSignaledAndPropagatedOnDispose() {
    var monitor = new CoordinatorStatusMonitor( _ =>
      Task.FromException<CoordinatorStatus>( new ArgumentException( "unexpected" ) ) );

    monitor.Start( CancellationToken.None );
    var exception = Assert.ThrowsAsync<ChannelClosedException>( async () => await NextUpdateAsync( monitor ) );

    Assert.That( exception!.InnerException, Is.TypeOf<ArgumentException>() );
    Assert.ThrowsAsync<ArgumentException>( async () => await monitor.DisposeAsync() );
  }

  private static Task<EnvironmentStatus> NextUpdateAsync( CoordinatorStatusMonitor monitor ) {
    return monitor.NextUpdateAsync( CancellationToken.None ).WaitAsync( TimeSpan.FromSeconds( 5 ) );
  }

  private static Task<T> ReadAsync<T>( Channel<T> channel ) {
    return channel.Reader.ReadAsync().AsTask().WaitAsync( TimeSpan.FromSeconds( 5 ) );
  }
}

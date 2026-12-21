using Drift.Coordinator.Services.Models;
using Drift.Coordinator.Services.Scans;
using Drift.Domain;
using Drift.Domain.Scan;

namespace Drift.Coordinator.Host.Tests;

internal sealed class ScanStateTests {
  [Test]
  public async Task Watch_CancellingOneWatcherDoesNotAffectOthers() {
    var scan = new ScanState( Guid.NewGuid(), 1 );
    using var cancellation = new CancellationTokenSource();
    await using var cancelled = scan.Watch( cancellation.Token ).GetAsyncEnumerator();
    await using var remaining = scan.Watch( CancellationToken.None ).GetAsyncEnumerator();
    Assert.That( await cancelled.MoveNextAsync(), Is.True );
    Assert.That( await remaining.MoveNextAsync(), Is.True );

    var next = cancelled.MoveNextAsync().AsTask();
    await cancellation.CancelAsync();
    Assert.CatchAsync<OperationCanceledException>( async () => await next );

    scan.Complete( new NetworkScanResult {
      Metadata = new Metadata { StartedAt = DateTime.UtcNow, EndedAt = DateTime.UtcNow },
      Progress = Percentage.Hundred,
      Status = ScanResultStatus.Success
    } );
    Assert.That( await remaining.MoveNextAsync(), Is.True );
    Assert.That( remaining.Current.Status, Is.EqualTo( ScanStatus.Completed ) );
    Assert.That( await remaining.MoveNextAsync(), Is.False );
  }
}
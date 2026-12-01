using System.Runtime.CompilerServices;
using System.Text.Json;
using Drift.Coordinator.Services.Models;
using Drift.Domain.Scan;

namespace Drift.Coordinator.Services.Scans;

/// <summary>Holds one scan's current state and broadcasts its latest updates to watchers.</summary>
internal sealed class ScanState( Guid id, int no ) {
  private readonly Lock _lock = new();
  private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private ScanStatus _status = ScanStatus.Queued;
  private byte _progress;
  private long _eventId;
  private NetworkScanResult? _result;
  private ScanEventData? _latestEvent;
  private bool _finished;

  public Guid Id => id;
  public int No => no;

  public NetworkScanResult? Result {
    get {
      lock ( _lock ) {
        return _result;
      }
    }
  }

  public ScanStatusResult ToResponse() {
    lock ( _lock ) {
      return new(id, _status, _progress);
    }
  }

  public async IAsyncEnumerable<ScanEventData> Watch( [EnumeratorCancellation] CancellationToken cancellationToken ) {
    long lastEventId = -1;
    while ( true ) {
      ScanEventData current;
      Task changed;
      bool finished;
      lock ( _lock ) {
        current = _latestEvent ?? new ScanEventData( _eventId, id, _status, _progress, null );
        changed = _changed.Task;
        finished = _finished;
      }

      if ( current.EventId > lastEventId ) {
        lastEventId = current.EventId;
        yield return current;
      }

      if ( finished ) {
        yield break;
      }

      await changed.WaitAsync( cancellationToken );
    }
  }

  public void Update( ScanStatus status, byte progress, NetworkScanResult? partialResult = null ) {
    lock ( _lock ) {
      if ( _finished ) {
        return;
      }

      _status = status;
      _progress = progress;
      var scanEvent = new ScanEventData(
        ++_eventId,
        id,
        status,
        progress,
#pragma warning disable SA1118
        partialResult is null
          ? null
          : JsonSerializer.SerializeToElement( partialResult, ScanJsonSerializerContext.Default.NetworkScanResult )
#pragma warning restore SA1118
      );
      Publish( scanEvent );
    }
  }

  public void Complete( NetworkScanResult result ) {
    lock ( _lock ) {
      if ( _finished ) {
        return;
      }

      _result = result;
      _status = ScanStatus.Completed;
      _progress = result.Progress.Value;
      var scanEvent = new ScanEventData(
        ++_eventId,
        id,
        _status,
        _progress,
        JsonSerializer.SerializeToElement( result, ScanJsonSerializerContext.Default.NetworkScanResult )
      );
      Publish( scanEvent );
      _finished = true;
    }
  }

  public void Finish( ScanStatus status ) {
    lock ( _lock ) {
      if ( _finished ) {
        return;
      }

      _status = status;
      _progress = 0;
      Publish( new ScanEventData( ++_eventId, id, status, _progress, null ) );
      _finished = true;
    }
  }

  // Called with _lock held, so reading state and capturing the next signal are atomic.
  private void Publish( ScanEventData scanEvent ) {
    _latestEvent = scanEvent;
    var changed = _changed;
    _changed = new TaskCompletionSource( TaskCreationOptions.RunContinuationsAsynchronously );
    changed.TrySetResult();
  }
}
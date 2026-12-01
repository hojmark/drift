using System.Diagnostics.CodeAnalysis;

namespace Drift.Coordinator.Services.Scans;

/// <summary>Tracks active scans and a bounded history of completed scans.</summary>
internal sealed class ScanCollection {
  internal const int CompletedScanRetentionLimit = 10;
  private readonly Lock _lock = new();
  private readonly Dictionary<Guid, ScanState> _scans = [];
  private readonly Queue<Guid> _completed = new();

  public void Add( ScanState scan ) {
    lock ( _lock ) {
      _scans.Add( scan.Id, scan );
    }
  }

  public bool ContainsKey( Guid id ) {
    lock ( _lock ) {
      return _scans.ContainsKey( id );
    }
  }

  public bool TryGetValue( Guid id, [NotNullWhen( true )] out ScanState? scan ) {
    lock ( _lock ) {
      return _scans.TryGetValue( id, out scan );
    }
  }

  public void MarkCompleted( ScanState scan ) {
    lock ( _lock ) {
      _completed.Enqueue( scan.Id );
      while ( _completed.Count > CompletedScanRetentionLimit ) {
        _scans.Remove( _completed.Dequeue() );
      }
    }
  }
}
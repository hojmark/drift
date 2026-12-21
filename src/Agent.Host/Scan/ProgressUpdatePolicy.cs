using Drift.Domain;
using Drift.Domain.Scan;
using Drift.Messaging.Protocol.Agent.Scan;
using Drift.Networking.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace Drift.Agent.Host.Scan;

internal sealed class ProgressUpdatePolicy {
  private readonly IStreamingMessageResponder<ScanSubnetProgress, ScanSubnetResponse> _responder;

  private byte _lastProgressPercentage;
  private uint _lastDeviceCount;
  private DateTime _lastSentAt = DateTime.UtcNow;

  public EventHandler<SubnetScanResult> Handle {
    get;
  }

  public ProgressUpdatePolicy( IStreamingMessageResponder<ScanSubnetProgress, ScanSubnetResponse> responder ) {
    _responder = responder;
    Handle = OnResultUpdated;
  }

  private void OnResultUpdated( object? sender, SubnetScanResult result ) {
    var progressPercentage = result.Progress.Value;
    var deviceCount = result.DiscoveredDevices.Length;
    var now = DateTime.UtcNow;

    bool progressThresholdReached = progressPercentage >= _lastProgressPercentage + 5;
    bool isFirstCompletion = progressPercentage == 100 && _lastProgressPercentage < 100;
    bool heartbeatDue = now - _lastSentAt > TimeSpan.FromSeconds( 10 );
    bool firstDeviceDiscovered = deviceCount > 0 && _lastDeviceCount == 0;

    if ( !( progressThresholdReached || isFirstCompletion || heartbeatDue || firstDeviceDiscovered ) ) {
      return;
    }

    _lastProgressPercentage = progressPercentage;
    _lastDeviceCount = (uint) deviceCount;
    _lastSentAt = now;

    var progressUpdate = new ScanSubnetProgress {
      ProgressPercentage = progressPercentage, DevicesFound = deviceCount, Status = result.Status.ToString()
    };

    _responder.SendProgress( progressUpdate );
  }
}
using Drift.Domain.Scan;

namespace Drift.Coordinator.Services.Models;

public sealed record ScanEventData(
  long EventId,
  Guid ScanId,
  ScanStatus Status,
  byte Progress,
  NetworkScanResult? Result = null
);
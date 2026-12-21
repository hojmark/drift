using Drift.Domain.Scan;

namespace Drift.Coordinator.Api.Control.Dtos;

public sealed record ScanEventDto(
  long EventId,
  Guid ScanId,
  ScanStatusDto Status,
  byte Progress,
  NetworkScanResult? Result = null
);
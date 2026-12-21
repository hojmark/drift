namespace Drift.Cli.Commands.Scan.Interactive;

internal enum EnvironmentStatus {
  Local,
  Checking,
  Ready,
  SpecMissing,
  Unavailable
}
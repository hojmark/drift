namespace Drift.Cli.Presentation.Rendering;

internal static class StatusColors {
  internal static string For( string status ) => status switch {
    "Connected" or "Ready" => "green",
    "Unavailable" or "Failed" => "red",
    "Local" or "Local scanning" => "cyan",
    _ => "yellow"
  };
}
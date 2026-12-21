namespace Drift.Cli.Commands.Scan.Models;

internal sealed class NotFoundGroup : ScanGroup {
  public override string Key => "not-found";

  public override string Name => "Not found";
}
namespace Drift.Cli.Commands.Scan.Models;

internal abstract class ScanGroup {
  public abstract string Key {
    get;
  }

  public abstract string Name {
    get;
  }

  public required List<Device> Devices {
    get;
    init;
  }

  public bool IsExpanded {
    get;
    set;
  } = true;
}
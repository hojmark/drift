using Drift.Domain;

namespace Drift.Cli.Commands.Scan.Models;

internal sealed class SubnetGroup : ScanGroup {
  public required CidrBlock Cidr {
    get;
    init;
  }

  public string? Id {
    get;
    set;
  }

  public override string Key => Cidr.ToString();

  public override string Name => string.IsNullOrWhiteSpace( Id )
    ? Cidr.ToString()
    : $"{Id} ({Cidr})";
}
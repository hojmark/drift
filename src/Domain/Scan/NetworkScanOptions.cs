namespace Drift.Domain.Scan;

public class NetworkScanOptions {
  public const uint MaxSubnetPingsPerSecond = 1000;

  public List<CidrBlock> Cidrs {
    get;
    init;
  } = [];

  public uint PingsPerSecond {
    get;
    init;
  } = 50;

  public IReadOnlyDictionary<CidrBlock, uint> SubnetPingsPerSecond {
    get;
    init;
  } = new Dictionary<CidrBlock, uint>();

  public uint GetPingsPerSecond( CidrBlock cidr ) =>
    SubnetPingsPerSecond.GetValueOrDefault( cidr, PingsPerSecond );

  /// <summary>Builds scan-rate overrides from enabled declared subnets.</summary>
  public static IReadOnlyDictionary<CidrBlock, uint> GetSubnetRates( IEnumerable<DeclaredSubnet> subnets ) {
    var rates = new Dictionary<CidrBlock, uint>();
    foreach ( var subnet in subnets.Where( subnet => subnet.Enabled != false && subnet.PingsPerSecond.HasValue ) ) {
      var rate = subnet.PingsPerSecond!.Value;
      if ( rate is < 1 or > MaxSubnetPingsPerSecond ) {
        throw new ArgumentOutOfRangeException(
          nameof(subnets), $"Subnet pings_per_second must be between 1 and {MaxSubnetPingsPerSecond}."
        );
      }

      rates[new CidrBlock( subnet.Address )] = rate;
    }

    return rates;
  }
}
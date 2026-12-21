using System.Collections.Immutable;
using System.Net.NetworkInformation;
using Drift.Cli.Abstractions;
using Drift.Cli.Commands.Init.Helpers;
using Drift.Cli.Presentation.Rendering;
using Drift.Cli.SpecFile;
using Drift.Cli.Tests.Utils;
using Drift.Cli.Tests.Utils.Testing;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Declared;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Extensions;
using Drift.Domain.Scan;
using Drift.Scanning.Scanners.Factories;
using Drift.Scanning.Subnets.Interface;
using Drift.Scanning.Tests.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NetworkInterface = Drift.Scanning.Subnets.Interface.NetworkInterface;

namespace Drift.Cli.Tests.Commands;

internal sealed partial class ScanCommandTests {
  private const string SpecName = "unittest";

  private static readonly INetworkInterface DefaultInterface = new NetworkInterface {
    Description = "eth0", OperationalStatus = OperationalStatus.Up, UnicastAddress = new CidrBlock( "192.168.0.0/24" )
  };

  private static IEnumerable<TestCaseData> DiscoveredDeviceLists {
    get {
      yield return new TestCaseData( new List<DiscoveredDevice>(), new List<INetworkInterface> { DefaultInterface } )
        .SetName( "No devices" );

      yield return new TestCaseData(
          new List<DiscoveredDevice> { new() { Addresses = [new IpV4Address( "192.168.0.5" )] } },
          new List<INetworkInterface> { DefaultInterface }
        )
        .SetName( "Single device" );

      yield return new TestCaseData(
          new List<DiscoveredDevice> {
            new() { Addresses = [new IpV4Address( "192.168.0.10" )] },
            new() { Addresses = [new IpV4Address( "192.168.0.20" ), new MacAddress( "7d:fb:d0:e6:80:ae" )] },
            new() { Addresses = [new IpV4Address( "192.168.0.30" )] }
          },
          new List<INetworkInterface> { DefaultInterface }
        )
        .SetName( "Multiple devices" );

      yield return new TestCaseData(
          new List<DiscoveredDevice> {
            new() { Addresses = [new IpV4Address( "192.168.32.10" )] },
            new() { Addresses = [new IpV4Address( "192.168.32.20" ), new MacAddress( "7d:fb:d0:e6:80:ae" )] },
            new() { Addresses = [new IpV4Address( "192.168.34.4" )] },
            new() { Addresses = [new IpV4Address( "172.19.0.10" )] }
          },
          new List<INetworkInterface> {
            new NetworkInterface {
              Description = "eth1",
              OperationalStatus = OperationalStatus.Up,
              UnicastAddress = new CidrBlock( "10.255.255.254/32" )
            },
            new NetworkInterface {
              Description = "eth2",
              OperationalStatus = OperationalStatus.Up,
              UnicastAddress = new CidrBlock( "192.168.32.0/20" )
            },
            new NetworkInterface {
              Description = "eth3",
              OperationalStatus = OperationalStatus.Up,
              UnicastAddress = new CidrBlock( "172.19.0.0/16" )
            }
          }
        )
        .SetName( "Multiple devices, multiple subnets" );
    }
  }

  private static IEnumerable<TestCaseData> WithSpecList {
    get {
      yield return new TestCaseData( new NetworkBuilder().Build(), new List<DiscoveredDevice>() )
        .SetName( "Empty spec, no devices" );

      yield return new TestCaseData(
          new NetworkBuilder()
            .AddDevice( [new MacAddress( "10:10:10:10:10:10", isId: true )], "device1" )
            .AddDevice( [new MacAddress( "20:20:20:20:20:20" ), new IpV4Address( "192.168.0.20" )], "device2" )
            .Build(),
          new List<DiscoveredDevice> {
            new() { Addresses = [new MacAddress( "10:10:10:10:10:10" ), new IpV4Address( "192.168.0.10" )] }
          }
        )
        .SetName( "One MAC match, declared without IP" );

      yield return new TestCaseData(
          new NetworkBuilder()
            .AddDevice(
              [
                new MacAddress( "10:10:10:10:10:10", isId: true ),
                new IpV4Address( "192.168.0.10", isId: false )
              ],
              "device1"
            )
            .AddDevice(
              [
                new MacAddress( "20:20:20:20:20:20" ),
                new IpV4Address( "192.168.0.20" )
              ],
              "device2"
            )
            .Build(),
          new List<DiscoveredDevice> {
            new() { Addresses = [new MacAddress( "10:10:10:10:10:10" ), new IpV4Address( "192.168.0.15" )] }
          }
        )
        .SetName( "One MAC match, discovered with different IP" );

      yield return new TestCaseData(
          new NetworkBuilder()
            .AddDevice(
              [
                new MacAddress( "10:10:10:10:10:10", isId: true ),
                new IpV4Address( "192.168.0.10", isId: false )
              ],
              "device1",
              state: DeclaredDeviceState.Dynamic
            )
            .AddDevice(
              [
                new MacAddress( "20:20:20:20:20:20", isId: true ),
              ],
              "device2",
              state: DeclaredDeviceState.Dynamic
            )
            .Build(),
          new List<DiscoveredDevice> { new() { Addresses = [new IpV4Address( "192.168.0.70" )] } }
        )
        .SetName( "Zero matches, two MACs declared" );

      yield return new TestCaseData(
          new NetworkBuilder()
            .AddDevice(
              [
                new MacAddress( "10:10:10:10:10:10", isId: true ),
                new IpV4Address( "192.168.0.10", isId: false )
              ],
              "device1",
              state: DeclaredDeviceState.Dynamic
            )
            .Build(),
          new List<DiscoveredDevice> {
            new() { Addresses = [new IpV4Address( "192.168.0.10" ), new MacAddress( "11:11:11:11:11:11" )] }
          }
        )
        .SetName( "Zero matches, discovered IP doesn't match declared IP" );
    }
  }

  [OneTimeSetUp]
  public void SetupOnce() {
    // Easier to validate in snapshots
    DeviceIdHighlighter.Style = IdMarkingStyle.Dot;
  }

  // [Combinatorial]
  [TestCaseSource( nameof(DiscoveredDeviceLists) )]
  public async Task WithoutSpec_Success_Test(
    List<DiscoveredDevice> discoveredDevices,
    List<INetworkInterface> interfaces
    /*, [Values( "", "normal", "log" )] string outputFormat */
  ) {
    // Arrange
    var serviceConfig = ConfigureServices( interfaces, discoveredDevices );

    // Act
    var (exitCode, output, error) = await DriftTestCli.InvokeAsync( "scan", serviceConfig );
    // var exitCode = await config.InvokeAsync( $"scan -o {outputFormat}" );

    // Assert
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( exitCode, Is.EqualTo( ExitCodes.Success ) );
      await Verify( output.ToString() + error )
        .UseFileName(
          $"{nameof(ScanCommandTests)}.{nameof(WithoutSpec_Success_Test)}.{TestContext.CurrentContext.Test.Name}"
        );
    }
  }

  [TestCaseSource( nameof(WithSpecList) )]
  public async Task WithSpec_Success_Test(
    Network network,
    List<DiscoveredDevice> discoveredDevices
  ) {
    // Arrange
    var serviceConfig = ConfigureServices(
      [
        new NetworkInterface {
          Description = "eth1",
          OperationalStatus = OperationalStatus.Up,
          UnicastAddress = new CidrBlock( "192.168.0.0/24" )
        }
      ],
      discoveredDevices,
      new Inventory { Network = network }
    );

    // Act
    var (exitCode, output, error) = await DriftTestCli.InvokeAsync( $"scan {SpecName}", serviceConfig );

    // Assert
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( exitCode, Is.EqualTo( ExitCodes.Success ) );
      await Verify( output.ToString() + error )
        .UseFileName(
          $"{nameof(ScanCommandTests)}.{nameof(WithSpec_Success_Test)}.{TestContext.CurrentContext.Test.Name}" );
    }
  }

  [Test]
  public async Task LocalScan_DoesNotShowEnvironmentHeader() {
    var serviceConfig = ConfigureServices( [DefaultInterface], [] );

    var (exitCode, output, _) = await DriftTestCli.InvokeAsync( "scan", serviceConfig );

    Assert.That( exitCode, Is.EqualTo( ExitCodes.Success ) );
    Assert.That( output.ToString(), Does.Not.Contain( "Environment: local" ) );
  }

  [Test]
  public async Task NonExistingSpecOption() {
    // Arrange / Act
    var (exitCode, output, error) = await DriftTestCli.InvokeAsync( "scan blah_spec.yaml" );

    // Assert
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( exitCode, Is.EqualTo( ExitCodes.GeneralError ) );
      await Verify( output.ToString() + error );
    }
  }

  [Test]
  public async Task UnloadableSpec_ReturnsSpecValidationError() {
    // Arrange: legacy (pre-agent) address format, which no longer deserializes
    var dir = Directory.CreateTempSubdirectory( "drift-test-" );
    try {
      var specPath = Path.Combine( dir.FullName, "legacy.spec.yaml" );
      await File.WriteAllTextAsync(
        specPath,
        """
        version: v1-preview
        network:
          devices:
            - id: client1
              addresses:
                - type: ip-v4
                  value: 192.168.0.101
        """
      );
      var serviceConfig = ConfigureServices( [DefaultInterface], [] );

      // Act
      var (exitCode, output, error) = await DriftTestCli.InvokeAsync( $"scan {specPath}", serviceConfig );

      // Assert
      var allOutput = output.ToString() + error;
      using ( Assert.EnterMultipleScope() ) {
        Assert.That( exitCode, Is.EqualTo( ExitCodes.SpecValidationError ) );
        Assert.That( allOutput, Does.Contain( "Network spec could not be loaded" ) );
        Assert.That( allOutput, Does.Not.Contain( "   at " ), "Stack trace should not be printed" );
      }
    }
    finally {
      dir.Delete( recursive: true );
    }
  }

  [Test]
  public async Task InvalidSubnetScanRate_ReturnsSpecValidationError() {
    var dir = Directory.CreateTempSubdirectory( "drift-test-" );
    try {
      var specPath = Path.Combine( dir.FullName, "invalid.spec.yaml" );
      await File.WriteAllTextAsync(
        specPath,
        """
        version: v1-preview
        network:
          subnets:
            - address: 198.18.0.0/16
              pings_per_second: 0
        """
      );
      var serviceConfig = ConfigureServices( [DefaultInterface], [] );

      var (exitCode, output, error) = await DriftTestCli.InvokeAsync( $"scan {specPath}", serviceConfig );

      using ( Assert.EnterMultipleScope() ) {
        Assert.That( exitCode, Is.EqualTo( ExitCodes.SpecValidationError ) );
        Assert.That( output.ToString() + error, Does.Contain( "Network spec could not be loaded" ) );
        Assert.That( output.ToString() + error, Does.Not.Contain( "   at " ) );
      }
    }
    finally {
      dir.Delete( recursive: true );
    }
  }

  [Test]
  public async Task WithSpec_DeclaredSubnetNotOnLocalInterface_Warns() {
    var inventory = new Inventory {
      Network = new Network { Subnets = [new DeclaredSubnet { Address = "192.168.10.0/24" }] }
    };
    var serviceConfig = ConfigureServices( [], [], inventory );

    var (exitCode, output, error) = await DriftTestCli.InvokeAsync( $"scan {SpecName}", serviceConfig );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( exitCode, Is.EqualTo( ExitCodes.Success ) );
      Assert.That(
        output.ToString() + error,
        Does.Contain(
          "Declared subnet 192.168.10.0/24 is not directly attached; scanning via routing (MAC addresses unavailable)."
        )
      );
    }
  }

  [Test]
  public async Task LocalScan_UsesDeclaredSubnetRateForAnAutomaticallyDiscoveredSubnet() {
    var rateLimitedCidr = new CidrBlock( "198.18.0.0/16" );
    var inventory = new Inventory {
      Network = new Network {
        Subnets = [new DeclaredSubnet { Address = rateLimitedCidr.ToString(), PingsPerSecond = 500 }]
      }
    };
    var recording = new RateRecordingOrchestrator();
    var configure = ConfigureServices(
      [
        DefaultInterface,
        new NetworkInterface {
          Description = "container", OperationalStatus = OperationalStatus.Up, UnicastAddress = rateLimitedCidr
        }
      ],
      [],
      inventory
    );

    var (exitCode, output, _) = await DriftTestCli.InvokeAsync( $"scan {SpecName}", services => {
      configure( services );
      services.Replace( ServiceDescriptor.Scoped<IScanOrchestrator>( _ => recording ) );
    } );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( exitCode, Is.EqualTo( ExitCodes.Success ) );
      Assert.That( recording.Options!.Cidrs, Has.Count.EqualTo( 2 ) );
      Assert.That( recording.Options.GetPingsPerSecond( rateLimitedCidr ), Is.EqualTo( 500 ) );
      Assert.That( recording.Options.GetPingsPerSecond( DefaultInterface.UnicastAddress!.Value ), Is.EqualTo( 50 ) );
      Assert.That( output.ToString(), Does.Contain( "00:02:11.0680000" ) );
    }
  }

  private sealed class RateRecordingOrchestrator : IScanOrchestrator {
    public event EventHandler<NetworkScanResult>? ResultUpdated;

    public NetworkScanOptions? Options {
      get;
      private set;
    }

    public Task<NetworkScanResult> ScanAsync(
      NetworkScanOptions options,
      Microsoft.Extensions.Logging.ILogger logger,
      CancellationToken cancellationToken
    ) {
      Options = options;
      var result = new NetworkScanResult {
        Metadata = new Metadata { StartedAt = default }, Status = ScanResultStatus.Success
      };
      ResultUpdated?.Invoke( this, result );
      return Task.FromResult( result );
    }
  }

  private static Action<IServiceCollection> ConfigureServices(
    List<INetworkInterface> interfaces,
    List<DiscoveredDevice> discoveredDevices,
    Inventory? inventory = null
  ) {
    return services => {
      services.Replace( ServiceDescriptor.Scoped<IInterfaceSubnetProvider>( _ =>
          new PredefinedInterfaceSubnetProvider( interfaces )
        )
      );

      if ( inventory != null ) {
        services.AddScoped<ISpecFileProvider>( _ =>
          new PredefinedSpecProvider( new Dictionary<string, Inventory> { { SpecName, inventory } } )
        );
      }

      services.AddScoped<IScanOrchestrator>( _ => new PredefinedScanOrchestrator(
          new NetworkScanResult {
            Metadata = new Metadata { StartedAt = default, EndedAt = default },
            Status = ScanResultStatus.Success,
            Subnets = interfaces.Count > 0
              ? [
                new SubnetScanResult {
                  CidrBlock = DefaultInterface.UnicastAddress!.Value,
                  DiscoveredDevices = discoveredDevices.ToImmutableArray(),
                  Metadata = new Metadata { StartedAt = default, EndedAt = default },
                  Status = ScanResultStatus.Success,
                  // TODO could/should also include ip's of non-discovered devices?
                  DiscoveryAttempts = discoveredDevices.Select( d =>
                      new IpV4Address( d.Get( AddressType.IpV4 ) ?? throw new Exception( "Device had no IPv4" ) )
                    )
                    .ToImmutableHashSet()
                }
              ]
              : []
          }
        )
      );

      // Register ISubnetScannerFactory for agent tests
      // Build a map of CIDR -> SubnetScanResult based on interfaces
      var resultsByCidr = interfaces.ToDictionary(
        iface => iface.UnicastAddress!.Value,
        iface => new SubnetScanResult {
          CidrBlock = iface.UnicastAddress!.Value,
          DiscoveredDevices = discoveredDevices.ToImmutableArray(),
          Metadata = new Metadata { StartedAt = default, EndedAt = default },
          Status = ScanResultStatus.Success,
          DiscoveryAttempts = discoveredDevices.Select( d =>
              new IpV4Address( d.Get( AddressType.IpV4 ) ?? throw new Exception( "Device had no IPv4" ) )
            )
            .ToImmutableHashSet()
        }
      );
      services.AddScoped<ISubnetScannerFactory>( _ => new MockSubnetScannerFactory( resultsByCidr ) );
    };
  }
}

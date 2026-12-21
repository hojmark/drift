using System.Collections.Immutable;
using System.Text.Json;
using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Commands.Scan.Rendering;
using Drift.Cli.Commands.Scan.ResultProcessors;
using Drift.Cli.Presentation.Console.Managers.Abstractions;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Declared;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;
using NSubstitute;
using Spectre.Console;

namespace Drift.Cli.Tests.Commands;

internal sealed class NetworkScanResultProcessorTests {
  [Test]
  public void Process_ShowsDeclaredSubnetIdsForScannedAndEmptySubnets() {
    var network = new Network {
      Subnets = [
        new DeclaredSubnet { Id = "home [lan]", Address = "192.168.0.0/24" },
        new DeclaredSubnet { Id = "iot", Address = "192.0.2.0/24" },
        new DeclaredSubnet { Address = "192.168.50.0/24" }
      ],
      Devices = [new DeclaredDevice { Id = "missing", Addresses = [new IpV4Address( "192.168.0.5" )] }]
    };
    var result = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = default },
      Status = ScanResultStatus.Success,
      Subnets = [
        new SubnetScanResult {
          CidrBlock = new CidrBlock( "192.168.0.0/24" ),
          Metadata = new Metadata { StartedAt = default },
          Status = ScanResultStatus.Success,
          DiscoveredDevices = [new DiscoveredDevice { Addresses = [new IpV4Address( "192.168.0.10" )] }]
        },
        new SubnetScanResult {
          CidrBlock = new CidrBlock( "198.51.100.0/24" ),
          Metadata = new Metadata { StartedAt = default },
          Status = ScanResultStatus.Success
        }
      ]
    };

    var groups = NetworkScanResultProcessor.Process( result, network );
    var rendered = RenderGroups( groups, 20, 0 );
    var scanned = groups.Single( group =>
      group is SubnetGroup subnetGroup && subnetGroup.Cidr == new CidrBlock( "192.168.0.0/24" )
    );
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( scanned.Name, Is.EqualTo( "home [lan] (192.168.0.0/24)" ) );
      Assert.That( scanned.Key, Is.EqualTo( "192.168.0.0/24" ) );
      Assert.That( rendered, Does.Contain( "home [lan] (192.168.0.0/24) (1 devices)" ) );
      Assert.That( rendered, Does.Contain( "iot (192.0.2.0/24) (0 devices)" ) );
      Assert.That( rendered, Does.Contain( "192.168.50.0/24 (0 devices)" ) );
      Assert.That( rendered, Does.Contain( "198.51.100.0/24 (0 devices)" ) );
      Assert.That( rendered, Does.Contain( "Not found (1 devices)" ) );
    }
  }

  [Test]
  public void Process_GroupsFoundAndNotFoundDevicesWithoutDuplicatingDeclarations() {
    var network = new Network {
      Subnets = [
        new DeclaredSubnet { Address = "192.168.0.0/24" },
        new DeclaredSubnet { Address = "192.0.2.0/24" },
        new DeclaredSubnet { Address = "192.168.50.0/24" }
      ],
      Devices = [
        new DeclaredDevice {
          Id = "moved", Addresses = [new MacAddress( "10:10:10:10:10:10" ), new IpV4Address( "192.168.0.10", false )]
        },
        new DeclaredDevice { Id = "missing", Addresses = [new IpV4Address( "192.168.0.20" )] },
        new DeclaredDevice { Id = "unscanned", Addresses = [new IpV4Address( "192.0.2.20" )] },
        new DeclaredDevice { Id = "mac-only", Addresses = [new MacAddress( "20:20:20:20:20:20" )] },
        new DeclaredDevice { Id = "disabled", Addresses = [new IpV4Address( "192.168.0.30" )], Enabled = false }
      ]
    };
    var result = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = default },
      Status = ScanResultStatus.InProgress,
      Subnets = [
        new SubnetScanResult {
          CidrBlock = new CidrBlock( "192.168.0.0/24" ),
          Metadata = new Metadata { StartedAt = default },
          Status = ScanResultStatus.InProgress,
          DiscoveryAttempts = ImmutableHashSet.Create( new IpV4Address( "192.168.0.20" ) )
        },
        new SubnetScanResult {
          CidrBlock = new CidrBlock( "198.51.100.0/24" ),
          Metadata = new Metadata { StartedAt = default },
          Status = ScanResultStatus.InProgress,
          DiscoveredDevices = [
            new DiscoveredDevice {
              Addresses = [new MacAddress( "10:10:10:10:10:10" ), new IpV4Address( "198.51.100.10" )]
            },
            new DiscoveredDevice { Addresses = [new IpV4Address( "198.51.100.11" )] }
          ]
        }
      ]
    };

    var groups = NetworkScanResultProcessor.Process( result, network );
    var found = groups.Single( group => group.Name == "198.51.100.0/24" );
    var notFound = groups.Single( group => group is NotFoundGroup );
    string? json = null;
    var output = Substitute.For<IJsonOutput>();
    output.When( writer => writer.WriteLine( Arg.Any<string>() ) )
      .Do( call => json = call.Arg<string>() );
    new JsonScanRenderer( output ).Render( groups );
    using var document = JsonDocument.Parse( json! );
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( groups.Single( group => group.Name == "192.168.0.0/24" ).Devices, Is.Empty );
      Assert.That( groups.Single( group => group.Name == "192.0.2.0/24" ).Devices, Is.Empty );
      Assert.That( groups.Single( group => group.Name == "192.168.50.0/24" ).Devices, Is.Empty );
      Assert.That( found.Devices, Has.Count.EqualTo( 2 ) );
      Assert.That(
        found.Devices.Single( device => device.Id.WithoutMarkup == "moved" ).State.Text, Does.Contain( "Online" )
      );
      Assert.That(
        notFound.Devices.Select( device => device.Id.WithoutMarkup ),
        Is.EquivalentTo( new[] { "missing", "unscanned", "mac-only" } )
      );
      Assert.That(
        notFound.Devices.Single( device => device.Id.WithoutMarkup == "missing" ).State.Text, Does.Contain( "Offline" )
      );
      Assert.That(
        notFound.Devices.Single( device => device.Id.WithoutMarkup == "unscanned" ).State.Text,
        Does.Contain( "Unknown (not scanned)" )
      );
      Assert.That(
        notFound.Devices.Single( device => device.Id.WithoutMarkup == "mac-only" ).State.Text,
        Does.Contain( "Unknown (scan coverage unknown)" )
      );
      Assert.That( document.RootElement.GetProperty( "subnets" ).GetArrayLength(), Is.EqualTo( 4 ) );
      Assert.That( document.RootElement.GetProperty( "notFound" ).GetArrayLength(), Is.EqualTo( 3 ) );
    }
  }

  [Test]
  public void NotFoundGroup_CanBeSelectedAndCollapsed() {
    var network = new Network {
      Devices = [new DeclaredDevice { Id = "missing", Addresses = [new IpV4Address( "192.168.0.20" )] }]
    };
    var result = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = default },
      Status = ScanResultStatus.InProgress,
      Subnets = [
        new SubnetScanResult {
          CidrBlock = new CidrBlock( "192.168.0.0/24" ),
          Metadata = new Metadata { StartedAt = default },
          Status = ScanResultStatus.InProgress
        }
      ]
    };
    var groups = NetworkScanResultProcessor.Process( result, network );
    var view = new ScanGroupView( () => 20 ) { Groups = groups };

    view.SelectNext();
    view.ToggleSelected();

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( groups[0].IsExpanded, Is.True );
      Assert.That( groups[1].IsExpanded, Is.False );
      Assert.That( Markup.Remove( groups[1].Devices[0].State.Text ), Is.EqualTo( "Unknown (not scanned)" ) );
    }
  }

  [Test]
  public void Render_SeparatesExpandedGroupsAndAccountsForScrolling() {
    var groups = new List<ScanGroup> {
      new SubnetGroup { Cidr = new CidrBlock( "192.168.0.0/24" ), Devices = [] },
      new SubnetGroup { Cidr = new CidrBlock( "198.51.100.0/24" ), Devices = [], IsExpanded = false }
    };

    var all = RenderGroups( groups, 3, 0 );
    var scrolled = RenderGroups( groups, 2, 1 );
    var expandedHeight = groups.GetHeight();
    groups[0].IsExpanded = false;
    var collapsed = RenderGroups( groups, 3, 0 );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( all, Does.Contain( "192.168.0.0/24 (0 devices)\n \n▸ 198.51.100.0/24" ) );
      Assert.That( scrolled, Does.StartWith( " \n▸ 198.51.100.0/24" ) );
      Assert.That( collapsed, Does.Contain( "192.168.0.0/24 (0 devices)\n▸ 198.51.100.0/24" ) );
      Assert.That( expandedHeight, Is.EqualTo( 3 ) );
      Assert.That( groups.GetHeight(), Is.EqualTo( 2 ) );
    }
  }

  [Test]
  public void Render_ClipsExpandedGroupsToViewport() {
    var result = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = default },
      Status = ScanResultStatus.Success,
      Subnets = [
        new SubnetScanResult {
          CidrBlock = new CidrBlock( "192.168.0.0/24" ),
          Metadata = new Metadata { StartedAt = default },
          Status = ScanResultStatus.Success,
          DiscoveredDevices = [
            new DiscoveredDevice { Addresses = [new IpV4Address( "192.168.0.1" )] },
            new DiscoveredDevice { Addresses = [new IpV4Address( "192.168.0.2" )] },
            new DiscoveredDevice { Addresses = [new IpV4Address( "192.168.0.3" )] }
          ]
        }
      ]
    };
    var groups = NetworkScanResultProcessor.Process(
      result,
      new Network { Subnets = [new DeclaredSubnet { Address = "198.51.100.0/24" }] }
    );

    var firstPage = RenderGroups( groups, 3, 0 );
    var secondPage = RenderGroups( groups, 3, 2 );
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( firstPage.Split( '\n', StringSplitOptions.RemoveEmptyEntries ), Has.Length.EqualTo( 3 ) );
      Assert.That( firstPage, Does.Contain( "..." ) );
      Assert.That( secondPage.Split( '\n', StringSplitOptions.RemoveEmptyEntries ), Has.Length.LessThanOrEqualTo( 3 ) );
      Assert.That( secondPage, Does.Contain( "192.168.0.2" ).And.Contain( "192.168.0.3" ) );
    }
  }

  private static string RenderGroups( List<ScanGroup> groups, uint height, uint offset ) {
    var output = new StringWriter();
    var console = AnsiConsole.Create( new AnsiConsoleSettings {
      Out = new AnsiConsoleOutput( output ), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors
    } );
    foreach ( var tree in TreeRenderer.Render( groups, null, height, offset ) ) {
      console.Write( tree );
    }

    return output.ToString().Replace( "\r\n", "\n", StringComparison.Ordinal );
  }
}
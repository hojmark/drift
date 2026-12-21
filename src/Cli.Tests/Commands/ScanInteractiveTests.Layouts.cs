using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Commands.Scan.ResultProcessors;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;
using Spectre.Console;

namespace Drift.Cli.Tests.Commands;

internal sealed partial class ScanInteractiveTests {
  [Test]
  public async Task Layout_RendersExpectedScreen() {
    // Arrange
    var (output, console) = CreateConsole();
    var layout = new ScanLayout( new NetworkId( "test-network" ), console );
    var cidr = new CidrBlock( "192.168.0.0/24" );
    layout.SetScanTree(
      TreeRenderer.Render(
        [new SubnetGroup { Cidr = cidr, Devices = [], IsExpanded = false }],
        cidr.ToString(),
        layout.AvailableRows,
        0
      )
    );
    layout.SetProgress( Percentage.Hundred );

    // Act
    console.Write( layout.Renderable );

    // Assert
    await Verify( output.ToString() );
  }

  [Test]
  public async Task Layout_RendersDiscoveredDevices() {
    // Arrange
    var (output, console) = CreateConsole();

    var cidr = new CidrBlock( "192.168.0.0/24" );
    var scanResult = new NetworkScanResult {
      Metadata = new Metadata { StartedAt = default, EndedAt = default },
      Status = ScanResultStatus.Success,
      Progress = Percentage.Hundred,
      Subnets = [
        new SubnetScanResult {
          CidrBlock = cidr,
          DiscoveredDevices = [
            new DiscoveredDevice { Addresses = [new IpV4Address( "192.168.0.10" )] },
            new DiscoveredDevice { Addresses = [new IpV4Address( "192.168.0.20" )] }
          ],
          Metadata = new Metadata { StartedAt = default, EndedAt = default },
          Status = ScanResultStatus.Success
        }
      ]
    };
    var layout = new ScanLayout( new NetworkId( "test-network" ), console );
    layout.SetScanTree(
      TreeRenderer.Render(
        NetworkScanResultProcessor.Process( scanResult, null ),
        cidr.ToString(),
        layout.AvailableRows,
        0
      )
    );
    layout.SetProgress( scanResult.Progress );

    // Act
    console.Write( layout.Renderable );

    // Assert
    await Verify( output.ToString() );
  }

  [Test]
  public async Task Layout_RendersEmptyStateWithoutCidrs() {
    // Arrange
    var (output, console) = CreateConsole();
    var layout = new ScanLayout( new NetworkId( "test-network" ), console );
    layout.SetScanTree( [] );
    layout.SetProgress( Percentage.Zero );

    // Act
    console.Write( layout.Renderable );

    // Assert
    await Verify( output.ToString() );
  }

  [Test]
  public async Task Layout_RendersCompletedEmptyStateWithoutCidrs() {
    // Arrange
    var (output, console) = CreateConsole();
    var layout = new ScanLayout( new NetworkId( "test-network" ), console );
    layout.SetScanTree( [] );
    layout.SetProgress( Percentage.Hundred );

    // Act
    console.Write( layout.Renderable );

    // Assert
    await Verify( output.ToString() );
  }

  private static (StringWriter Output, IAnsiConsole Console) CreateConsole() {
    var output = new StringWriter();
    var console = AnsiConsole.Create( new AnsiConsoleSettings {
      Out = new AnsiConsoleOutput( output ),
      Ansi = AnsiSupport.No,
      ColorSystem = ColorSystemSupport.NoColors,
      Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false }
    } );
    console.Profile.Width = 90;
    console.Profile.Height = 20;

    return ( output, console );
  }
}

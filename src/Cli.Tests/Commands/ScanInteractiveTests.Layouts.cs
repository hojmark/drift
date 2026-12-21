using Drift.Cli.Commands.Scan.Interactive;
using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Commands.Scan.ResultProcessors;
using Drift.Domain;
using Drift.Domain.Device.Addresses;
using Drift.Domain.Device.Discovered;
using Drift.Domain.Scan;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drift.Cli.Tests.Commands;

internal sealed partial class ScanInteractiveTests {
  [Test]
  public async Task Layout_RendersExpectedScreen() {
    // Arrange
    var (output, console) = CreateConsole();
    var layout = new ScanLayout( new NetworkId( "test-network" ), "local", EnvironmentStatus.Local, console );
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
    var layout = new ScanLayout( new NetworkId( "test-network" ), "local", EnvironmentStatus.Local, console );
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
    var layout = new ScanLayout( new NetworkId( "test-network" ), "local", EnvironmentStatus.Local, console );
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
    var layout = new ScanLayout( new NetworkId( "test-network" ), "local", EnvironmentStatus.Local, console );
    layout.SetScanTree( [] );
    layout.SetProgress( Percentage.Hundred );

    // Act
    console.Write( layout.Renderable );

    // Assert
    await Verify( output.ToString() );
  }

  [TestCase( "local", "local" )]
  [TestCase( "lab [west]", "lab [west]" )]
  public void Layout_ShowsEnvironmentWithUnknownNetwork( string environment, string expected ) {
    var (output, console) = CreateConsole();
    var layout = new ScanLayout( null, environment, EnvironmentStatus.Local, console );

    console.Write( layout.Renderable );

    var header = output.ToString().Split( '\n' )[0].TrimEnd( '\r' );
    Assert.That( header, Does.StartWith( "unknown network" ).And.EndWith( expected ) );
    Assert.That( header.Length, Is.EqualTo( console.Profile.Width ) );
  }

  [TestCase( 25 )]
  [TestCase( 40 )]
  [TestCase( 120 )]
  public void Layout_RightAlignsEnvironmentAtDifferentWidths( int width ) {
    var (output, console) = CreateConsole();
    console.Profile.Width = width;
    var layout = new ScanLayout( new NetworkId( "test-network" ), "production", EnvironmentStatus.Ready, console );

    console.Write( layout.Renderable );

    var header = output.ToString().Split( '\n' )[0].TrimEnd( '\r' );
    Assert.That( header, Does.StartWith( "test-network ✓" ).And.EndWith( "production" ) );
    Assert.That( header, Does.Not.Contain( "Environment:" ) );
    Assert.That( header.Length, Is.EqualTo( width ) );
  }

  [Test]
  public void Layout_UsesStatusColorsAndUpdatesHeader() {
    var output = new StringWriter();
    var console = AnsiConsole.Create( new AnsiConsoleSettings {
      Out = new AnsiConsoleOutput( output ),
      Ansi = AnsiSupport.Yes,
      ColorSystem = ColorSystemSupport.Standard,
      Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false }
    } );
    console.Profile.Width = 90;
    console.Profile.Height = 20;
    var layout = new ScanLayout( null, "site-a", EnvironmentStatus.Local, console );

    AssertColor( EnvironmentStatus.Local, Color.Cyan );
    AssertColor( EnvironmentStatus.Checking, Color.Yellow );
    AssertColor( EnvironmentStatus.Ready, Color.Green );
    AssertColor( EnvironmentStatus.SpecMissing, Color.Yellow );
    AssertColor( EnvironmentStatus.Unavailable, Color.Red );

    void AssertColor( EnvironmentStatus status, Color color ) {
      layout.SetEnvironmentStatus( status );
      var environment = layout.Renderable.GetSegments( console ).Single( segment => segment.Text.Contains( "site-a" ) );
      Assert.That( environment.Style.Foreground, Is.EqualTo( color ), $"Color for {status}" );
    }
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
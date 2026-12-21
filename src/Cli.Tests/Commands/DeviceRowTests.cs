using Drift.Cli.Commands.Scan.Interactive;
using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Presentation.Rendering;
using Drift.Cli.Presentation.Rendering.DeviceState;
using Drift.Domain;
using Spectre.Console;

namespace Drift.Cli.Tests.Commands;

internal sealed class DeviceRowTests {
  [Test]
  public void InteractiveView_TruncatesOnlyVendorToFitPanel() {
    var output = Render( 80 );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( output, Does.Contain( "192.0.2.51" ) );
      Assert.That( output, Does.Contain( "02-00-00-00-00-01" ) );
      Assert.That( output, Does.Contain( "demo-device" ) );
      Assert.That( output, Does.Contain( "Online" ) );
      Assert.That( output, Does.Contain( "…" ) );
      Assert.That( output, Does.Not.Contain( "Corporation With A Very Long Name" ) );
      Assert.That( output, Does.Contain( "Short Vendor" ) );
      Assert.That(
        output.Split( '\n' ).Count( line => line.Contains( "demo-device", StringComparison.Ordinal ) ),
        Is.EqualTo( 1 )
      );
    }
  }

  [Test]
  public void InteractiveView_ShowsFullVendorWhenThereIsRoom() {
    var output = Render( 150 );

    Assert.That( output, Does.Contain( "Example [Lab] Corporation With A Very Long Name" ) );
  }

  [Test]
  public void InteractiveView_TruncatesForLogPanelWidth() {
    var output = Render( 160, showLog: true );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( output, Does.Contain( "demo-device" ) );
      Assert.That( output, Does.Contain( "…" ) );
      Assert.That( output, Does.Not.Contain( "Corporation With A Very Long Name" ) );
    }
  }

  [Test]
  public void InteractiveView_TruncatesVendorWhenScrolled() {
    var output = Render( 80, scrollOffset: 1 );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( output, Does.Contain( "demo-device" ) );
      Assert.That( output, Does.Contain( "…" ) );
    }
  }

  [Test]
  public void InteractiveView_DoesNotTruncateOtherValuesWhenVendorCannotFit() {
    var id = new string( 'x', 60 );
    var device = CreateDevice( id, "Vendor" );
    var groups = new List<ScanGroup> { new SubnetGroup { Cidr = new CidrBlock( "192.0.2.0/24" ), Devices = [device] } };
    var output = new StringWriter();
    var console = AnsiConsole.Create( new AnsiConsoleSettings {
      Out = new AnsiConsoleOutput( output ), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors
    } );
    console.Profile.Width = 50;
    console.Write( new DeviceRow( device, groups, truncateVendor: true ) );
    var unwrapped = string.Concat( output.ToString().Where( character => !char.IsWhiteSpace( character ) ) );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( unwrapped, Does.Contain( id ) );
      Assert.That( unwrapped, Does.Contain( "192.0.2.51" ) );
      Assert.That( unwrapped, Does.Contain( "02-00-00-00-00-01" ) );
      Assert.That( unwrapped, Does.Not.Contain( "Vendor" ) );
    }
  }

  private static string Render( int width, bool showLog = false, uint scrollOffset = 0 ) {
    var output = new StringWriter();
    var console = AnsiConsole.Create( new AnsiConsoleSettings {
      Out = new AnsiConsoleOutput( output ), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors
    } );
    console.Profile.Width = width;
    console.Profile.Height = 15;
    var layout =
      new ScanLayout( new NetworkId( "test" ), "local", EnvironmentStatus.Local, console ) { ShowLogs = showLog };
    var groups = new List<ScanGroup> {
      new SubnetGroup {
        Cidr = new CidrBlock( "192.0.2.0/24" ),
        Devices = [
          CreateDevice( "demo-device", "Example [Lab] Corporation With A Very Long Name" ),
          CreateDevice( "other", "Short Vendor" )
        ]
      }
    };
    layout.SetScanTree( TreeRenderer.Render( groups, null, layout.AvailableRows, scrollOffset ) );
    console.Write( layout.Renderable );
    return output.ToString();
  }

  private static Device CreateDevice( string id, string vendor ) => new() {
    Ip = new DisplayValue( "192.0.2.51" ),
    Mac = new DisplayValue( "02-00-00-00-00-01" ),
    Id = new DisplayValue( id ),
    State = DeviceRenderState.From( DeviceState.KnownExpectedOnline ),
    Vendor = vendor
  };
}
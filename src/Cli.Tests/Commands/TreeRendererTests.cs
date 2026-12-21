using Drift.Cli.Commands.Scan.Interactive.Ui;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Presentation.Rendering;
using Drift.Cli.Presentation.Rendering.DeviceState;
using Drift.Domain;
using Spectre.Console;

namespace Drift.Cli.Tests.Commands;

internal sealed class TreeRendererTests {
  [Test]
  public void Render_ClipsAtHeaderAndDisplaysEllipsisOnlyWhenThereIsRoom() {
    var groups = CreateGroups();

    var headerOnly = Render( groups, 1, 0 );
    var withEllipsis = Render( groups, 2, 0 );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( headerOnly, Does.Contain( "192.168.0.0/24" ).And.Not.Contain( "..." ) );
      Assert.That( headerOnly, Does.Not.Contain( "192.168.0.1 " ) );
      Assert.That( withEllipsis, Does.Contain( "..." ).And.Not.Contain( "192.168.0.1 " ) );
    }
  }

  [Test]
  public void Render_ScrollsThroughDevicesAndSeparator() {
    var groups = CreateGroups();

    var devices = Render( groups, 2, 1 );
    var separator = Render( groups, 2, 4 );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( devices, Does.Contain( "192.168.0.1" ).And.Contain( "192.168.0.2" ) );
      Assert.That( devices, Does.Not.Contain( "192.168.0.3" ) );
      Assert.That( separator, Does.StartWith( " \n" ).And.Contain( "10.0.0.0/24" ) );
      Assert.That( Render( groups, 0, 0 ), Is.Empty );
      Assert.That( Render( groups, 2, 6 ), Is.Empty );
    }
  }

  [Test]
  public void Render_WithoutAccordionSymbolsOmitsSeparators() {
    var output = Render( CreateGroups(), 10, 0, showAccordionSymbols: false );

    Assert.That( output, Does.Contain( "192.168.0.3" ).And.Contain( "10.0.0.0/24" ) );
    Assert.That( output, Does.Not.Contain( "▾" ).And.Not.Contain( "▸" ).And.Not.Contain( "\n \n" ) );
  }

  private static List<ScanGroup> CreateGroups() => [
    new SubnetGroup {
      Cidr = new CidrBlock( "192.168.0.0/24" ),
      Devices = [CreateDevice( "192.168.0.1" ), CreateDevice( "192.168.0.2" ), CreateDevice( "192.168.0.3" )]
    },
    new SubnetGroup { Cidr = new CidrBlock( "10.0.0.0/24" ), Devices = [] }
  ];

  private static Device CreateDevice( string ip ) => new() {
    Ip = new DisplayValue( ip ),
    Mac = new DisplayValue( "n/a" ),
    Id = new DisplayValue( "n/a" ),
    State = DeviceRenderState.From( DeviceState.KnownExpectedOnline )
  };

  private static string Render( List<ScanGroup> groups, uint height, uint offset, bool showAccordionSymbols = true ) {
    var output = new StringWriter();
    var console = AnsiConsole.Create( new AnsiConsoleSettings {
      Out = new AnsiConsoleOutput( output ), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors
    } );
    foreach ( var tree in TreeRenderer.Render( groups, null, height, offset, showAccordionSymbols ) ) {
      console.Write( tree );
    }

    return output.ToString().Replace( "\r\n", "\n", StringComparison.Ordinal );
  }
}
using System.Globalization;
using System.Text;
using Drift.Cli.Commands.Scan.Models;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drift.Cli.Commands.Scan.Interactive.Ui;

/// <summary>Renders a device, shortening only its vendor name to fit the available width.</summary>
internal sealed class DeviceRow( Device device, List<ScanGroup> groups, bool truncateVendor ) : IRenderable {
  public Measurement Measure( RenderOptions options, int maxWidth ) =>
    CreateMarkup( maxWidth ).Measure( options, maxWidth );

  public IEnumerable<Segment> Render( RenderOptions options, int maxWidth ) =>
    CreateMarkup( maxWidth ).Render( options, maxWidth );

  private IRenderable CreateMarkup( int maxWidth ) {
    var prefix =
      $"{device.Ip.PadRight( groups.GetIpWidth() )}  " +
      $"{device.Mac.PadRight( groups.GetMacWidth() )}  " +
      $"{device.Id.PadRight( groups.GetIdWidth() )}  " +
      device.State.Text;

    var vendor = device.Vendor;
    if ( truncateVendor && vendor is not null ) {
      var available = maxWidth - Markup.Remove( prefix ).GetCellWidth() - 2;
      vendor = available > 0 ? TruncateVendor( vendor, available ) : null;
    }

    var suffix = vendor is not null ? $"  [grey]{Markup.Escape( vendor )}[/]" : string.Empty;
    return new Markup( prefix + suffix + ( truncateVendor ? string.Empty : "  " ) );
  }

  private static string TruncateVendor( string vendor, int maxWidth ) {
    if ( vendor.GetCellWidth() <= maxWidth ) {
      return vendor;
    }

    var result = new StringBuilder();
    var elements = StringInfo.GetTextElementEnumerator( vendor );
    var remaining = maxWidth - 1; // Reserve one cell for the ellipsis.
    while ( elements.MoveNext() ) {
      var element = elements.GetTextElement();
      var width = element.GetCellWidth();
      if ( width > remaining ) {
        break;
      }

      result.Append( element );
      remaining -= width;
    }

    return result.ToString().TrimEnd() + "…";
  }
}
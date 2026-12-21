using Drift.Cli.Commands.Scan.Models;

namespace Drift.Cli.Commands.Scan.Interactive.Ui;

internal static class ScanGroupRenderingExtensions {
  internal static int GetHeight( this List<ScanGroup> groups ) =>
    groups.Sum( GetHeight ) + groups.SkipLast( 1 ).Count( group => group.IsExpanded );

  internal static int GetHeight( this ScanGroup group ) => 1 + ( group.IsExpanded ? group.Devices.Count : 0 );

  internal static int GetIpWidth( this List<ScanGroup> groups ) {
    return groups.SelectMany( group => group.Devices ).Max( device => device.Ip.WithoutMarkup.Length );
  }

  internal static int GetMacWidth( this List<ScanGroup> groups ) {
    return groups.SelectMany( group => group.Devices ).Max( device => device.Mac.WithoutMarkup.Length );
  }

  internal static int GetIdWidth( this List<ScanGroup> groups ) {
    return groups.SelectMany( group => group.Devices ).Max( device => device.Id.WithoutMarkup.Length );
  }

  internal static int GetStateTextWidth( this List<ScanGroup> groups ) {
    // TODO raw version does not exist
    return groups.SelectMany( group => group.Devices ).Max( device => device.State.Text.Length );
  }
}
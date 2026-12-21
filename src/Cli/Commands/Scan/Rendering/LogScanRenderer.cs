using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Presentation.Console.Managers.Abstractions;
using Drift.Cli.Presentation.Rendering;
using Drift.Cli.Presentation.Rendering.DeviceState;
using Microsoft.Extensions.Logging;

namespace Drift.Cli.Commands.Scan.Rendering;

internal class LogScanRenderer( ILogOutput log ) : IRenderer<List<ScanGroup>> {
  public void Render( List<ScanGroup> groups ) {
    foreach ( var group in groups ) {
      var conformant = group.Devices.All( d => d.State.State.IsConformant() );

      log.Log(
        conformant ? LogLevel.Information : LogLevel.Warning,
        "{Group} conforms to spec: {Conformant}",
        group is NotFoundGroup ? group.Name : $"Subnet {group.Name}",
        conformant
      );

      foreach ( var device in group.Devices ) {
        log.LogWarning( "Device" );
        log.Log(
          device.State.State.IsConformant() ? LogLevel.Information : LogLevel.Warning,
          "IPv4: {Ipv4}, MAC: {Mac}, Conformant: {Conformant}, State: {State}, Vendor: {Vendor}",
          device.Ip.WithoutMarkup,
          device.Mac.WithoutMarkup,
          device.State.State.IsConformant(),
          device.State.State,
          device.Vendor
        );
      }
    }
  }
}

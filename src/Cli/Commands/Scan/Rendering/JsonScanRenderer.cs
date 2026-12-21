using System.Text.Json;
using System.Text.Json.Serialization;
using Drift.Cli.Commands.Scan.Models;
using Drift.Cli.Presentation.Console.Managers.Abstractions;
using Drift.Cli.Presentation.Rendering;
using Spectre.Console;

namespace Drift.Cli.Commands.Scan.Rendering;

internal sealed class JsonScanRenderer( IJsonOutput output ) : IRenderer<List<ScanGroup>> {
  public void Render( List<ScanGroup> groups ) {
    var result = new JsonScanOutput(
      groups.OfType<SubnetGroup>().Select( subnet => new JsonSubnet(
        subnet.Cidr.ToString(),
        subnet.Devices.Count,
        subnet.Devices.Select( ToJsonDevice ).ToArray()
      ) ).ToArray(),
      groups.OfType<NotFoundGroup>().FirstOrDefault()?.Devices.Select( ToJsonDevice ).ToArray()
    );

    output.WriteLine( JsonSerializer.Serialize( result, JsonScanJsonSerializerContext.Default.JsonScanOutput ) );
  }

  private static JsonDevice ToJsonDevice( Device device ) => new(
    device.Ip.WithoutMarkup,
    device.Mac.WithoutMarkup,
    Markup.Remove( device.State.Text )
  );
}

internal sealed record JsonScanOutput(
  JsonSubnet[] Subnets,
  [property: JsonIgnore( Condition = JsonIgnoreCondition.WhenWritingNull )]
  JsonDevice[]? NotFound
);

internal sealed record JsonSubnet( string Cidr, int DeviceCount, JsonDevice[] Devices );

internal sealed record JsonDevice( string Ip, string Mac, string State );

[JsonSourceGenerationOptions( PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true )]
[JsonSerializable( typeof(JsonScanOutput) )]
internal sealed partial class JsonScanJsonSerializerContext : JsonSerializerContext;

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Drift.Domain.Device.Addresses;

namespace Drift.Serialization.Converters;

public sealed class IpV4AddressSetConverter : JsonConverter<ImmutableHashSet<IpV4Address>> {
  public override ImmutableHashSet<IpV4Address>? Read(
    ref Utf8JsonReader reader,
    Type typeToConvert,
    JsonSerializerOptions options
  ) {
    if ( reader.TokenType != JsonTokenType.StartArray ) {
      throw new JsonException( "Expected array" );
    }

    var builder = ImmutableHashSet.CreateBuilder<IpV4Address>();

    while ( reader.Read() ) {
      if ( reader.TokenType == JsonTokenType.EndArray ) {
        return builder.ToImmutable();
      }

      if ( reader.TokenType is not (JsonTokenType.String or JsonTokenType.Null) ) {
        throw new JsonException( "Expected an IPv4 address string" );
      }

      var ipAddress = reader.GetString();
      if ( ipAddress != null ) {
        builder.Add( new IpV4Address( ipAddress ) );
      }
    }

    throw new JsonException( "Unexpected end of JSON" );
  }

  public override void Write(
    Utf8JsonWriter writer,
    ImmutableHashSet<IpV4Address> value,
    JsonSerializerOptions options
  ) {
    writer.WriteStartArray();

    foreach ( var ip in value ) {
      writer.WriteStringValue( ip.Value );
    }

    writer.WriteEndArray();
  }
}
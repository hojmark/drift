using System.Text.Json;
using Drift.Spec.Schema;

namespace Drift.Spec.Tests;

internal sealed class SchemaTests {
  [TestCase( SpecVersion.V1_preview )]
  public void EmbeddedSchemaIsUpdated( SpecVersion version ) {
    // Arrange / Act
    var runtimeGeneratedSchema = SchemaGenerator.Generate( version );
    var embeddedSchema = SpecSchemaProvider.GetAsText( version );

    // Assert
    Assert.That( runtimeGeneratedSchema, Is.EqualTo( embeddedSchema ), "Embedded schema is not up to date" );
  }

  [TestCase( "server" )]
  [TestCase( "settings" )]
  [TestCase( "settings.properties.unknown_devices" )]
  [TestCase( "settings.properties.undeclared_connections" )]
  [TestCase( "settings.properties.ping_throttling" )]
  [TestCase( "settings.properties.scan_only_declared_subnets" )]
  [TestCase( "agents.items.properties.policy" )]
  public void UnimplementedProperties_AreMarkedUnsupported( string path ) {
    using var document = JsonDocument.Parse( SpecSchemaProvider.GetAsText( SpecVersion.V1_preview ) );
    var property = document.RootElement.GetProperty( "properties" );
    foreach ( var segment in path.Split( '.' ) ) {
      property = property.GetProperty( segment );
    }

    Assert.That( property.GetProperty( "description" ).GetString(), Is.EqualTo( "UNSUPPORTED" ) );
  }
}
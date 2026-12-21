using Drift.Coordinator.Services.Spec;
using Drift.Coordinator.Services.State;
using Drift.Domain;
using Drift.Spec.Schema;
using Drift.Spec.Serialization;
using Drift.Spec.Validation;

namespace Drift.Coordinator.Host.Tests;

internal sealed class SpecServiceTests {
  private const string Original = """
                                  version: v1-preview
                                  network:
                                    subnets:
                                      - address: 10.42.0.0/24
                                  """;

  private const string Replacement = """
                                     version: v1-preview
                                     network:
                                       subnets:
                                         - address: 10.43.0.0/24
                                     """;

  [TestCase( "ipv4", "999.999.999.999", false )]
  [TestCase( "mac", "not-a-mac", false )]
  [TestCase( "ipv4", "999.999.999.999", true )]
  [TestCase( "mac", "not-a-mac", true )]
  public async Task ReplaceAsync_InvalidDomainAddress_PreservesExistingSpec(
    string addressType, string address, bool isInfo
  ) {
    var invalidAddress = $"{addressType}: {address}";
    var identity = isInfo ? "hostname: test" : invalidAddress;
    var info = isInfo ? invalidAddress : "hostname: test";
    var invalid = $"""
                   version: v1-preview
                   network:
                     devices:
                       - addresses:
                           {identity}
                         info:
                           {info}
                   """;
    Assert.That( SpecValidator.Validate( invalid, SpecVersion.V1_preview ).IsValid, Is.True );

    var store = new InMemorySpecStore();
    var coordinatorSpec = new CoordinatorSpec( store );
    var service = new SpecService( store, coordinatorSpec );

    var result = await service.ReplaceAsync( invalid, CancellationToken.None );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( result.IsValid, Is.False );
      Assert.That( result.Errors.Select( error => error.Message ), Has.Some.Contains( address ) );
      Assert.That( store.LoadYaml(), Is.EqualTo( Original ) );
      Assert.That( coordinatorSpec.View.Network.Subnets.Single().Address, Is.EqualTo( "10.42.0.0/24" ) );
    }
  }

  [Test]
  public void ReplaceAsync_WhenPersistenceFails_PreservesLoadedInventory() {
    var store = new FailingSpecStore();
    var coordinatorSpec = new CoordinatorSpec( store );
    var service = new SpecService( store, coordinatorSpec );

    Assert.ThrowsAsync<IOException>( async () => await service.ReplaceAsync( Replacement, CancellationToken.None ) );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( store.LoadYaml(), Is.EqualTo( Original ) );
      Assert.That( coordinatorSpec.View.Network.Subnets.Single().Address, Is.EqualTo( "10.42.0.0/24" ) );
    }
  }

  private sealed class FailingSpecStore : ICoordinatorSpecStore {
    public string LoadYaml() => Original;

    public Inventory Load() => YamlConverter.Deserialize( Original );

    public Task ReplaceAsync( string yaml, CancellationToken cancellationToken ) =>
      Task.FromException( new IOException( "Write failed" ) );
  }

  private sealed class InMemorySpecStore : ICoordinatorSpecStore {
    private string _yaml = Original;

    public string LoadYaml() => _yaml;

    public Inventory Load() => YamlConverter.Deserialize( _yaml );

    public Task ReplaceAsync( string yaml, CancellationToken cancellationToken ) {
      _yaml = yaml;
      return Task.CompletedTask;
    }
  }
}
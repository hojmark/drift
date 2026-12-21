using Drift.Domain.Device.Declared;
using Drift.Spec.Dtos.V1_preview;
using Drift.Spec.Dtos.V1_preview.Mappers;
using Drift.Spec.Serialization;

namespace Drift.Spec.Tests;

internal sealed class MapperTests {
  [Test]
  public void Subnet_ScanRate_RoundTrips() {
    var dto = new DriftSpec {
      Version = "v1-preview",
      Network = new Network { Subnets = [new Subnet { Address = "198.18.0.0/16", PingsPerSecond = 500 }] }
    };

    var domain = Mapper.ToDomain( dto );
    var roundTripped = Mapper.ToDto( domain );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( domain.Network.Subnets.Single().PingsPerSecond, Is.EqualTo( 500 ) );
      Assert.That( roundTripped.Network.Subnets!.Single().PingsPerSecond, Is.EqualTo( 500 ) );
    }
  }

  [Test]
  public void Subnet_ScanRate_YamlRoundTrips() {
    const string yaml = """
                        version: v1-preview
                        network:
                          subnets:
                            - address: 198.18.0.0/16
                              pings_per_second: 500
                        """;

    var inventory = YamlConverter.Deserialize( yaml );
    var roundTripped = YamlConverter.Serialize( inventory );

    using ( Assert.EnterMultipleScope() ) {
      Assert.That( inventory.Network.Subnets.Single().PingsPerSecond, Is.EqualTo( 500 ) );
      Assert.That( roundTripped, Does.Contain( "pings_per_second: 500" ) );
    }
  }

  [TestCase( 0 )]
  [TestCase( 1001 )]
  public void Subnet_InvalidScanRate_CannotBeDeserialized( int rate ) {
    var yaml = $"""
                version: v1-preview
                network:
                  subnets:
                    - address: 198.18.0.0/16
                      pings_per_second: {rate}
                """;

    Assert.Throws<ArgumentOutOfRangeException>( () => YamlConverter.Deserialize( yaml ) );
  }

  [Test]
  public void Device_WithoutState_DefaultsToUp() {
    // Arrange
    var dto = new DriftSpec {
      Version = "v1-preview",
      Network = new Network {
        Devices = [
          new Device { Addresses = new Addresses { Ipv4 = "192.168.1.10" } }
        ]
      }
    };

    // Act
    var domain = Mapper.ToDomain( dto );

    // Assert
    Assert.That( domain.Network.Devices, Has.Count.EqualTo( 1 ) );
    Assert.That( domain.Network.Devices[0].State, Is.EqualTo( DeclaredDeviceState.Up ) );
  }

  [Test]
  public void Device_WithExplicitDownState_IsMapped() {
    // Arrange
    var dto = new DriftSpec {
      Version = "v1-preview",
      Network = new Network {
        Devices = [
          new Device { Addresses = new Addresses { Ipv4 = "192.168.1.10" }, State = DeviceState.Down }
        ]
      }
    };

    // Act
    var domain = Mapper.ToDomain( dto );

    // Assert
    Assert.That( domain.Network.Devices[0].State, Is.EqualTo( DeclaredDeviceState.Down ) );
  }

  [Test]
  public void Device_InfoAddresses_AreMappedAsNonIdentity() {
    // Arrange
    var dto = new DriftSpec {
      Version = "v1-preview",
      Network = new Network {
        Devices = [
          new Device {
            Addresses = new Addresses { Ipv4 = "192.168.1.10" }, Info = new Addresses { Hostname = "nas.local" }
          }
        ]
      }
    };

    // Act
    var domain = Mapper.ToDomain( dto );

    // Assert
    var addresses = domain.Network.Devices[0].Addresses;
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( addresses, Has.Count.EqualTo( 2 ) );
      Assert.That( addresses.Single( a => a.Value == "192.168.1.10" ).IsId, Is.True );
      Assert.That( addresses.Single( a => a.Value == "nas.local" ).IsId, Is.False );
    }

    // Round-trip: info address must come back under `info:`, not `addresses:`
    var roundTripped = Mapper.ToDto( domain );
    var device = roundTripped.Network.Devices![0];
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( device.Addresses.Ipv4, Is.EqualTo( "192.168.1.10" ) );
      Assert.That( device.Addresses.Hostname, Is.Null );
      Assert.That( device.Info?.Hostname, Is.EqualTo( "nas.local" ) );
    }
  }

  [Test]
  public void Server_IsMappedToDomainAndBack() {
    // Arrange
    var dto = new DriftSpec {
      Version = "v1-preview", Network = new Network(), Server = new Server { Address = "http://server:5000" }
    };

    // Act
    var domain = Mapper.ToDomain( dto );
    var roundTripped = Mapper.ToDto( domain );

    // Assert
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( domain.Server?.Address, Is.EqualTo( "http://server:5000" ) );
      Assert.That( roundTripped.Server?.Address, Is.EqualTo( "http://server:5000" ) );
    }
  }

  [Test]
  public void AgentPolicy_IsMappedToDomainAndBack() {
    // Arrange
    var dto = new DriftSpec {
      Version = "v1-preview",
      Network = new Network(),
      Agents = [
        new Agent {
          Id = "agentid_test1",
          Address = "http://agent1:5000",
          Policy = [
            new Policy {
              To = ["router"],
              Expect = "reachable",
              Port = [443],
              Protocol = "tcp",
              Probe = ["tls"],
              Fallback = "gateway"
            }
          ]
        }
      ]
    };

    // Act
    var domain = Mapper.ToDomain( dto );
    var roundTripped = Mapper.ToDto( domain );

    // Assert
    var domainPolicy = domain.Agents[0].Policy?[0];
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( domainPolicy?.To, Is.EquivalentTo( ["router"] ) );
      Assert.That( domainPolicy?.Expect, Is.EqualTo( "reachable" ) );
      Assert.That( domainPolicy?.Port, Is.EquivalentTo( [443] ) );
      Assert.That( domainPolicy?.Protocol, Is.EqualTo( "tcp" ) );
      Assert.That( domainPolicy?.Probe, Is.EquivalentTo( ["tls"] ) );
      Assert.That( domainPolicy?.Fallback, Is.EqualTo( "gateway" ) );
    }

    var roundTrippedPolicy = roundTripped.Agents?[0].Policy?[0];
    using ( Assert.EnterMultipleScope() ) {
      Assert.That( roundTrippedPolicy?.To, Is.EquivalentTo( ["router"] ) );
      Assert.That( roundTrippedPolicy?.Expect, Is.EqualTo( "reachable" ) );
    }
  }
}

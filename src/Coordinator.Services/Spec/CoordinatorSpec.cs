using Drift.Coordinator.Services.State;
using Drift.Domain;

namespace Drift.Coordinator.Services.Spec;

/// <summary>
/// Owns the coordinator's currently loaded inventory and its agent declarations.
/// </summary>
public sealed class CoordinatorSpec {
  private Inventory _inventory;

  public CoordinatorSpec( ICoordinatorSpecStore specStore ) {
    _inventory = specStore.Load();
  }

  internal CoordinatorSpec( Inventory inventory ) {
    _inventory = inventory;
  }

  /// <summary>
  /// Installs the validated inventory after the spec file changes.
  /// </summary>
  internal void Replace( Inventory inventory ) {
    _inventory = inventory;
  }

  public CoordinatorSpecView View {
    get {
      var inventory = _inventory;
      return new CoordinatorSpecView(
        inventory.Network,
        inventory.Server,
        inventory.Settings,
        inventory.Agents.AsReadOnly()
      );
    }
  }
}
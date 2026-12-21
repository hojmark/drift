using Drift.Coordinator.Services.State;
using Drift.Domain;
using Drift.Spec.Schema;
using Drift.Spec.Serialization;
using Drift.Spec.Validation;

namespace Drift.Coordinator.Services.Spec;

/// <summary>
/// Validates and persists the coordinator's declarative specification.
/// </summary>
public sealed class SpecService(
  ICoordinatorSpecStore specStore,
  CoordinatorSpec coordinatorSpec
) {
  private readonly SemaphoreSlim _replaceLock = new(1, 1);

  public string GetYaml() => specStore.LoadYaml();

  public async Task<ValidationResult> ReplaceAsync( string yaml, CancellationToken cancellationToken ) {
    var validation = SpecValidator.Validate( yaml, SpecVersion.V1_preview );

    if ( !validation.IsValid ) {
      return validation;
    }

    Inventory inventory;
    try {
      inventory = YamlConverter.Deserialize( yaml );
    }
    catch ( Exception exception ) when ( exception is ArgumentException or FormatException ) {
      return new ValidationResult { IsValid = false, Errors = [new ValidationError { Message = exception.Message }] };
    }

    await _replaceLock.WaitAsync( cancellationToken );
    try {
      await specStore.ReplaceAsync( yaml, cancellationToken );
      coordinatorSpec.Replace( inventory );
    }
    finally {
      _replaceLock.Release();
    }

    return validation;
  }
}
using LaptopCare.Core.Storage;

namespace LaptopCare.Application.Abstractions;

/// <summary>
/// Narrow execution boundary for supervised duplicate recycling. A production
/// implementation may exist only if it can establish all of these guarantees:
/// act on the exact validated file identity, scope and path state; never follow a
/// reparse point or replaced path; never substitute a different file; and never
/// fall back to permanent deletion. No Windows API implementation currently meets
/// this contract, so no production implementation is provided.
/// </summary>
public interface IDuplicateRecyclingExecutionBoundary
{
    /// <summary>
    /// True only when the implementation can guarantee identity-bound recycling
    /// without a permanent-delete fallback. The portable engine refuses execution
    /// when this is false.
    /// </summary>
    bool GuaranteesIdentityBoundRecycling { get; }

    /// <summary>
    /// Submits one already validated target. The implementation must return Failed
    /// when it knows the target was not recycled, Recycled only with positive
    /// evidence for the exact validated identity, and Submitted when the effect
    /// cannot be established. It must not throw for a known failure.
    /// </summary>
    ValueTask<DuplicateRecyclingBoundaryResult> RecycleAsync(DuplicateRecyclingBoundaryTarget target);
}

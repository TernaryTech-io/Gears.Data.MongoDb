using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace Gears.Data.MongoDb;

/// <summary>
/// Generates the shadow <c>Id</c> that EF keys owned collection elements by (together with the
/// owner's key), which MongoDB doesn't generate. Ids are random positive integers rather than a
/// counter, so elements added in a later process don't reuse the ids of an owner's stored ones;
/// two elements of the same owner colliding is about one in two billion.
/// </summary>
public class OwnedElementIdGenerator : ValueGenerator<int>
{
    /// <inheritdoc/>
    public override bool GeneratesTemporaryValues => false;

    /// <inheritdoc/>
    public override int Next(EntityEntry entry)
        => Random.Shared.Next(1, int.MaxValue);
}

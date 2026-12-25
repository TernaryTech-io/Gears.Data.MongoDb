using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.ValueGeneration;
using MongoDB.Bson;

namespace Gears.Data.MongoDb;

/// <summary>
/// Makes a new <c>ObjectId</c> as text, for an <see cref="ExternalRecord"/>'s
/// <see cref="DbColumnAttribute.ObjectId"/> key.
/// </summary>
public class ObjectIdTextGenerator : ValueGenerator<string>
{
    /// <inheritdoc/>
    public override bool GeneratesTemporaryValues => false;

    /// <inheritdoc/>
    public override string Next(EntityEntry entry) => ObjectId.GenerateNewId().ToString();
}

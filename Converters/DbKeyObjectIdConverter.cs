using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MongoDB.Bson;

namespace Gears.Data.MongoDb;

/// <summary>
/// EF Core value converter storing a <see cref="Key"/> as a MongoDB <see cref="ObjectId"/>.
/// </summary>
public class KeyObjectIdConverter : ValueConverter<Key, ObjectId>
{
    /// <summary>Initializes a new instance of the <see cref="KeyObjectIdConverter"/> class.</summary>
    public KeyObjectIdConverter() : base(v => new ObjectId(v.ToByteArray()), v => new Key(v.ToByteArray()))
    {
    }
}

/// <summary>
/// EF Core value converter storing a MongoDB <see cref="ObjectId"/> as a <see cref="Key"/>.
/// </summary>
public class ObjectIdKeyConverter : ValueConverter<ObjectId, Key>
{
    /// <summary>Initializes a new instance of the <see cref="ObjectIdKeyConverter"/> class.</summary>
    public ObjectIdKeyConverter() : base(v => new Key(v.ToByteArray()), v => new ObjectId(v.ToByteArray()))
    {
    }
}

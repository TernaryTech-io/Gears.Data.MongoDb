using Microsoft.EntityFrameworkCore;

namespace Gears.Data.MongoDb;

/// <summary>
/// MongoDB provider options: database settings plus the action that configures the
/// <see cref="DbContextOptionsBuilder"/> (e.g. calling <c>UseMongoDB</c>).
/// </summary>
public class MongoDbDataSourceOptions : EntityFrameworkProviderOptions<DbContextOptionsBuilder>
{
}

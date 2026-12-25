using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using MongoDB.EntityFrameworkCore.Extensions;

namespace Gears.Data.MongoDb;

/// <summary>
/// Creates and deletes the MongoDB database behind a data source. Collections play the part of
/// tables: <see cref="CreateTables"/> creates the missing ones and their indexes, and
/// <see cref="DeleteTables"/> drops the data source's own. MongoDB has no schemas.
/// </summary>
/// <typeparam name="TData">The MongoDB data source type.</typeparam>
[DataSourceProvider(DataSourceProvider.MongoDb)]
public class MongoDbDataSourceBuilder<TData> : EFCoreDataSourceBuilder<TData>
        where TData : DbContext, IDatabaseSource
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MongoDbDataSourceBuilder{TData}"/> class.
    /// </summary>
    /// <param name="logger">The logger used by the builder.</param>
    /// <param name="contextFactory">The factory used to open data source instances.</param>
    public MongoDbDataSourceBuilder(ILogger<MongoDbDataSourceBuilder<TData>> logger, MongoDbDataSourceFactory contextFactory)
        : base(logger, contextFactory)
    {
    }

    /// <summary>Does nothing: MongoDB has no schemas.</summary>
    /// <returns><see cref="BuildResultStatus.NoChanges"/>.</returns>
    public override BuildResult CreateSchema()
        => BuildResult.NoChanges(NoSchemasMessage);

    /// <summary>Does nothing: MongoDB has no schemas.</summary>
    /// <returns><see cref="BuildResultStatus.NoChanges"/>.</returns>
    public override BuildResult UpdateSchema()
        => BuildResult.NoChanges(NoSchemasMessage);

    /// <summary>Same as <see cref="DeleteTables"/>: MongoDB has no schemas.</summary>
    /// <inheritdoc/>
    public override BuildResult DeleteSchema()
        => DeleteTables();

    private const string NoSchemasMessage = "MongoDB doesn't support schemas, so this does nothing.";

    /// <summary>
    /// Creates the data source's missing collections and their indexes (EF's
    /// <c>EnsureCreated</c>); existing ones are left as they are.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult CreateTables()
    {
        try
        {
            using var db = OpenDataSource();
            var created = db.Database.EnsureCreated();
            Logger.LogDebug("Ensured the collections and indexes of {DataSource}.", typeof(TData).Name);
            return created
                ? BuildResult.Success($"Created the collections and indexes of {typeof(TData).Name}.")
                : BuildResult.NoChanges($"The collections of {typeof(TData).Name} already exist; their indexes are ensured.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to create the collections of {typeof(TData).Name}.");
        }
    }

    /// <summary>Same as <see cref="CreateTables"/>.</summary>
    /// <inheritdoc/>
    public override BuildResult UpdateTables()
        => CreateTables();

    /// <summary>Same as <see cref="CreateTables"/>.</summary>
    /// <inheritdoc/>
    public override BuildResult UpdateDatabase()
        => CreateTables();

    /// <summary>
    /// Drops the data source's collections (other collections in the database are kept).
    /// Refused for an existing database.
    /// </summary>
    /// <inheritdoc/>
    public override BuildResult DeleteTables()
    {
        if (Settings.Mode == DataSourceMode.ExistingDatabase)
            return Refuse($"Refusing to drop collections: {typeof(TData).Name} is configured as an existing database.");
        try
        {
            using var db = OpenDataSource();
            var collections = db.Model.GetEntityTypes()
                .Where(e => !e.IsOwned())
                .Select(e => e.GetCollectionName())
                .Distinct()
                .ToList();
            var database = new MongoClient(Settings.ConnectionString).GetDatabase(DatabaseName);
            foreach (var collection in collections)
                database.DropCollection(collection);
            Logger.LogInformation("Dropped {Count} collections of {DataSource}.", collections.Count, typeof(TData).Name);
            return BuildResult.Success($"Dropped the {collections.Count} collections of {typeof(TData).Name}.");
        }
        catch (Exception ex)
        {
            return Fail(ex, $"Failed to drop the collections of {typeof(TData).Name}.");
        }
    }

    /// <summary>The database name: <see cref="DatabaseSettings.DatabaseName"/>, otherwise the connection string's.</summary>
    private string DatabaseName
        => Settings.DatabaseName ?? MongoUrl.Create(Settings.ConnectionString).DatabaseName;
}

using Microsoft.Extensions.Logging;

namespace Gears.Data.MongoDb;

/// <summary>
/// Creates MongoDB data sources.
/// </summary>
public class MongoDbDataSourceFactory : EFCoreDataSourceFactory
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MongoDbDataSourceFactory"/> class.
    /// </summary>
    /// <param name="sp">The service provider used to resolve dependencies.</param>
    /// <param name="options">The MongoDB provider options.</param>
    /// <param name="logFactory">The logger factory used to create loggers.</param>
    public MongoDbDataSourceFactory(IServiceProvider sp, MongoDbDataSourceOptions options, ILoggerFactory logFactory)
        : base(sp, options, logFactory)
    {
    }
}

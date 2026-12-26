using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.EntityFrameworkCore.Extensions;
using System.Reflection;

namespace Gears.Data.MongoDb;

/// <summary>
/// The base for MongoDB data sources, built on the MongoDB EF Core provider. Stores
/// <see cref="Key"/>s as <c>ObjectId</c>s in <c>_id</c>, embeds owned types as sub-documents,
/// and disables EF's automatic transactions (MongoDB transactions require a replica set).
/// </summary>
/// <typeparam name="TData">The concrete data source type deriving from this class.</typeparam>
/// <typeparam name="TRecord">The record interface (or base type) served by this data source.</typeparam>
[DataSourceProvider(DataSourceProvider.MongoDb)]
public abstract class MongoDbDataSource<TData, TRecord> : EFCoreDataSource<TData, TRecord, Key>, IDatabaseSource, IDataSource
    where TRecord : IRecord
    where TData : DbContext, IDatabaseSource<TRecord, Key>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MongoDbDataSource{TData, TRecord}"/> class.
    /// </summary>
    /// <param name="settings">The database settings.</param>
    /// <param name="options">The EF Core context options.</param>
    /// <param name="logger">The logger used by the data source.</param>
    public MongoDbDataSource(DatabaseSettings settings, DbContextOptions options, ILogger logger) : base(settings, options, logger)
    {
        Database.AutoTransactionBehavior = AutoTransactionBehavior.Never;
    }

    /// <summary>
    /// Maps <c>Id</c> to MongoDB's <c>_id</c> element, stored as an <c>ObjectId</c> and generated
    /// by <see cref="KeyValueGenerator"/>. An <c>ObjectId</c> sorts by its bytes, as a
    /// <see cref="Key"/> does, so queries may sort by and compare it on the server.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder ConfigureKey(EntityTypeBuilder builder)
    {
        builder
            .HasKey("Id");
        builder
            .Property("Id")
            .HasElementName("_id")
            .HasConversion(new KeyObjectIdConverter())
            .HasOrderPreservingStorage()
            .HasValueGenerator<KeyValueGenerator>();
        return builder;
    }

    /// <summary>
    /// Maps a record type (see the base). An <see cref="ExternalRecord"/>'s collection is its
    /// <see cref="DbTableAttribute"/> name: EF's MongoDB provider reads its own collection name, not
    /// the table name the base sets. Gears.Data's own records keep the collections they have.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder BuildEntity(ModelBuilder _this, Type recordType)
    {
        var builder = base.BuildEntity(_this, recordType);
        if (ExternalKeys.IsExternal(recordType))
            builder.ToCollection(Settings.Naming.TableName(recordType.Name, recordType.TableAttribute()?.Name));
        return builder;
    }

    /// <summary>
    /// Configures an <see cref="ExternalRecord"/>'s key (see the base): a single key property is the
    /// document's <c>_id</c>. MongoDB makes no keys, so a whole-number key is the application's; an
    /// <see cref="DbColumnAttribute.ObjectId"/> key is made on insert (unless
    /// <see cref="KeyGeneration.None"/>), as a <see cref="Guid"/> key is by EF.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder ConfigureExternalKey(EntityTypeBuilder builder, Type recordType)
    {
        // EF found the embedded types' navigations when the entity was added, before it had this
        // key, and keyed them by a temporary one, which it then stores in each embedded document.
        // Dropped here, they're made again by BuildRelationships, keyed by the record's own key.
        foreach (var embedded in recordType.GetProperties().Where(p => p.GetCustomAttribute<DbOwnsOneAttribute>() != null || p.GetCustomAttribute<DbOwnsManyAttribute>() != null))
            builder.Ignore(embedded.Name);
        base.ConfigureExternalKey(builder, recordType);
        var properties = ExternalKeys.Properties(recordType);
        if (properties.Count == 1)
            builder.Property(properties[0].Name).HasElementName("_id");
        foreach (var property in properties)
        {
            var generated = property.GetCustomAttribute<KeyAttribute>(true)!.Generated;
            if (property.GetCustomAttribute<DbColumnAttribute>()?.IsObjectId == true && property.PropertyType == typeof(string))
            {
                // Empty text is "not set" too, as models start a string with it.
                if (generated != KeyGeneration.None)
                    builder.Property(property.Name).HasValueGenerator<ObjectIdTextGenerator>().ValueGeneratedOnAdd().HasSentinel(string.Empty);
            }
            else if ((Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) != typeof(Guid))
                builder.Property(property.Name).ValueGeneratedNever();
        }
        return builder;
    }

    /// <summary>
    /// Configures <see cref="DbOwnsOneAttribute"/>/<see cref="DbOwnsManyAttribute"/> properties as
    /// embedded sub-documents. <see cref="DbHasOneAttribute"/>/<see cref="DbHasManyAttribute"/>
    /// properties aren't configured: see <see cref="BuildHasOne"/>.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder BuildRelationships(EntityTypeBuilder _this, Type recordType)
    {
        var properties = recordType.GetProperties();
        foreach (var p in properties.Where(p => p.GetCustomAttribute<DbOwnsOneAttribute>() != null))
            BuildOwnsOne(_this, recordType, p);
        foreach (var p in properties.Where(p => p.GetCustomAttribute<DbOwnsManyAttribute>() != null))
            BuildOwnsMany(_this, recordType, p);
        return _this;
    }

    /// <summary>
    /// Stamps <see cref="IRecord.Version"/> (see the base) and maintains <see cref="IRecord.TimeStamp"/>:
    /// <c>1</c> for added records, incremented for modified ones. EF checks the original value on
    /// update, so a record changed elsewhere since it was read fails to save.
    /// </summary>
    protected override void UpdateTimestamps()
    {
        base.UpdateTimestamps();
        foreach (var entry in ChangeTracker.Entries<IRecord>())
        {
            if (entry.Entity is ExternalRecord)
                continue;
            if (entry.State is EntityState.Added)
                entry.Entity.TimeStamp = 1L;
            else if (entry.State is EntityState.Modified)
                entry.Entity.TimeStamp = Convert.ToInt64(entry.Entity.TimeStamp ?? 0L) + 1;
        }
    }

    /// <summary>
    /// Maps a scalar property. The BSON element name is <see cref="DbColumnAttribute.Name"/>, or the
    /// property name with <see cref="NamingSettings.ColumnCasing"/> applied (the key stays <c>_id</c>);
    /// <see cref="DbColumnAttribute.Order"/>/<see cref="DbColumnAttribute.TypeName"/> are
    /// relational-only and ignored. <see cref="Key"/> properties are stored as <c>ObjectId</c>s,
    /// and the <see cref="DbVersionAttribute"/> property is the row version.
    /// </summary>
    /// <inheritdoc/>
    protected override PropertyBuilder BuildProperty(EntityTypeBuilder _this, PropertyInfo property)
    {
        var builder = base.BuildProperty(_this, property);
        // The key is always stored in "_id" (see ConfigureKey).
        if (property.Name != nameof(IRecord.Id))
        {
            var elementName = Settings.Naming.ColumnName(property.Name, property.GetCustomAttribute<DbColumnAttribute>()?.Name);
            if (elementName != property.Name)
                builder.HasElementName(elementName);
        }
        if (property.PropertyType == typeof(Key))
            builder.HasConversion(new KeyObjectIdConverter()).HasOrderPreservingStorage();
        if (property.GetCustomAttribute<DbColumnAttribute>()?.IsObjectId == true && property.PropertyType == typeof(string))
            builder.HasBsonRepresentation(BsonType.ObjectId).HasOrderPreservingStorage();
        // MongoDB doesn't generate row versions, so the [DbVersion] property is a concurrency
        // token the data source increments itself (see UpdateTimestamps).
        if (property.VersionAttribute() != null)
        {
            builder.IsConcurrencyToken()
                .HasConversion(new ValueConverter<object, long>(v => Convert.ToInt64(v), v => v));
        }
        return builder;
    }
 
    /// <summary>
    /// Embeds the property's value as a sub-document of the parent - MongoDB's native
    /// equivalent of an EF owned type. Unlike the Cosmos provider, MongoDB's EF Core
    /// provider maps owned types directly and does not use `.ToJson()`.
    /// <see cref="DbRelationAttribute.InverseRelation"/> and
    /// <see cref="DbRelationAttribute.InverseProperty"/> are not read here: an embedded
    /// sub-document isn't a separate collection, so there's no inverse navigation to
    /// relate back to.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder BuildOwnsOne(EntityTypeBuilder _this, Type recordType, PropertyInfo property)
    {
        _this.OwnsOne(property.PropertyType, property.Name, owned => ConfigureOwned(owned, property, property.PropertyType));
        return _this;
    }

    /// <summary>
    /// Names an embedded type's elements as the existing documents have them: the navigation's
    /// and each property's <see cref="DbColumnAttribute.Name"/> (no casing is applied inside an
    /// embedded document), <see cref="DbColumnAttribute.ObjectId"/> text, and the types it embeds in
    /// turn.
    /// </summary>
    private static void ConfigureOwned(OwnedNavigationBuilder owned, PropertyInfo navigation, Type type)
    {
        if (navigation.GetCustomAttribute<DbColumnAttribute>()?.Name is { } element)
            owned.HasElementName(element);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Ignore())
            {
                owned.Ignore(property.Name);
                continue;
            }
            if (property.GetCustomAttribute<DbOwnsOneAttribute>() != null)
            {
                owned.OwnsOne(property.PropertyType, property.Name, inner => ConfigureOwned(inner, property, property.PropertyType));
                continue;
            }
            if (property.GetCustomAttribute<DbOwnsManyAttribute>() != null && property.PropertyType.IsEnumerableOrCollection())
            {
                var elementType = property.PropertyType.GetCollectionTypeVariable();
                owned.OwnsMany(elementType, property.Name, inner =>
                {
                    if (elementType.GetProperty("Id") == null)
                        inner.Property<int>("Id").HasValueGenerator<OwnedElementIdGenerator>();
                    ConfigureOwned(inner, property, elementType);
                });
                continue;
            }
            if (property.GetCustomAttribute<DbRelationAttribute>() != null)
            {
                owned.Ignore(property.Name);
                continue;
            }
            var column = property.GetCustomAttribute<DbColumnAttribute>();
            if (column?.Name is null && column?.IsObjectId != true)
                continue;
            var builder = owned.Property(property.PropertyType, property.Name);
            if (column.Name is { } name)
                builder.HasElementName(name);
            if (column.IsObjectId && property.PropertyType == typeof(string))
                builder.HasBsonRepresentation(BsonType.ObjectId).HasOrderPreservingStorage();
        }
    }

    /// <summary>
    /// Embeds each element of the property's collection as a sub-document array on the
    /// parent. Same rationale as <see cref="BuildOwnsOne"/> for why
    /// <see cref="DbRelationAttribute.InverseRelation"/> and
    /// <see cref="DbRelationAttribute.InverseProperty"/> are not read here.
    /// </summary>
    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The property is not a collection.</exception>
    protected override EntityTypeBuilder BuildOwnsMany(EntityTypeBuilder _this, Type recordType, PropertyInfo property)
    {
        if (!property.PropertyType.IsEnumerableOrCollection())
            throw new ArgumentException("A property marked with 'DbOwnsMany' must be a collection type (ICollection<T> or IEnumerable<T>).");
        var elementType = property.PropertyType.GetCollectionTypeVariable();
        // EF keys owned elements by (owner, Id) and expects the store to generate Id; MongoDB
        // doesn't, so every element would get 0 and a second one couldn't be tracked.
        _this.OwnsMany(elementType, property.Name, owned =>
        {
            if (elementType.GetProperty("Id") == null)
                owned.Property<int>("Id").HasValueGenerator<OwnedElementIdGenerator>();
            ConfigureOwned(owned, property, elementType);
        });
        return _this;
    }

    /// <summary>
    /// MongoDB's EF Core provider has no concept of foreign keys or cross-collection
    /// relationships, so a `DbHasOne` navigation can't be auto-configured the way it is
    /// for relational providers. The navigation property is excluded from the model;
    /// model a manual reference as a plain scalar id property instead (see
    /// <see cref="DbHasOneAttribute"/>'s XML docs).
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder BuildHasOne(EntityTypeBuilder _this, Type recordType, PropertyInfo property)
    {
        _this.Ignore(property.Name);
        return _this;
    }

    /// <summary>
    /// Same rationale as <see cref="BuildHasOne"/> - MongoDB has no foreign-key
    /// relationships, so a `DbHasMany` navigation is excluded from the model rather than
    /// auto-configured. See <see cref="DbHasManyAttribute"/>'s XML docs.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder BuildHasMany(EntityTypeBuilder _this, Type recordType, PropertyInfo property)
    {
        _this.Ignore(property.Name);
        return _this;
    }

    /// <summary>
    /// Configures an index per ungrouped <see cref="DbIndexAttribute"/> property and one
    /// composite index per <see cref="DbIndexAttribute.GroupId"/>.
    /// </summary>
    /// <inheritdoc/>
    protected override EntityTypeBuilder BuildIndexes(EntityTypeBuilder _this, Type type)
    {
        if (!IsValidType(type))
            return _this;

        var props = type.GetProperties()
            .Where(p => p.GetCustomAttribute<DbIndexAttribute>() != null)
            .ToList();
        if (props.Count == 0)
            return _this;

        foreach (var p in props.Where(p => p.Index().GroupId < 0))
        {
            _this.HasIndex(p.Name)
                .IsUnique(p.Index().Unique)
                .IsDescending(p.Index().IsDecendng);
        }
        var groups = props.Where(p => p.Index().GroupId >= 0)
            .GroupBy(p => p.Index().GroupId);
        foreach (var group in groups)
            BuildIndex(_this, group);
        return _this;
    }

    /// <summary>
    /// Builds a composite (multi-property) index. <see cref="DbIndexAttribute.Name"/>
    /// and <see cref="DbIndexAttribute.FilterSql"/> are relational-only concepts and are
    /// not applied here - see their XML docs.
    /// </summary>
    /// <inheritdoc/>
    protected override IndexBuilder BuildIndex(EntityTypeBuilder _this, IGrouping<long, PropertyInfo> group)
    {
        var properties = group.Select(p => p.Name).ToArray();
        bool unique = group.Any(p => p.Index().Unique);
        bool descending = group.Any(p => p.Index().IsDecendng);
        IndexBuilder indexBuilder = _this.HasIndex(properties)
            .IsUnique(unique);
        if (descending)
            indexBuilder.IsDescending(descending);
        return indexBuilder;
    }
}

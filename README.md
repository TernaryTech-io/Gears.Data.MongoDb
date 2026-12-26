# Gears.Data.MongoDb

MongoDB provider for Gears.Framework, built on Entity Framework Core (`MongoDB.EntityFrameworkCore`).

## Usage

Derive a data source and a provider for your record interface:

```csharp
public class CustomerDb : MongoDbDataSource<CustomerDb, ICustomerRecord>
{
    public CustomerDb(DatabaseSettings settings, DbContextOptions options, ILogger logger)
        : base(settings, options, logger) { }
}

public class CustomerProvider : MongoDbDataProvider<CustomerDb, ICustomerRecord>
{
    public CustomerProvider(ILogger<CustomerProvider> logger, MongoDbDataSourceFactory factory)
        : base(logger, factory) { }
}
```

Then register them:

```csharp
services.UseMongoDbDataSource<ICustomerRecord>(s => s
    .UseConnection("mongodb://localhost:27017", databaseName: "shop"));

// or from appsettings.json (TernaryData:DataSources:Customers):
services.UseMongoDbDataSource<ICustomerRecord>(configuration, "Customers");
```

`UseMongoDB` is applied for you with the connection string and `DatabaseName` (or the database named in the connection string). Pass a final `options => ...` argument for other `DbContextOptionsBuilder` configuration. See the [Gears.Framework data guide](https://github.com/TernaryTech-io/Gears.Framework/blob/main/docs/gears-data.md) for every setting.

`ICustomerRecord` is your record interface (extending `IRecord`). Concrete record types implementing it are discovered and mapped automatically from the `Db*` attributes in Gears.Framework when `AutoConfigure` is on.

## Mapping

- `Id` is stored in `_id` as an `ObjectId` (`KeyObjectIdConverter`), and other `Key` properties are stored the same way.
- `[DbColumn("name")]` sets the BSON element name; otherwise it's the property name with `Naming.ColumnCasing` applied. `Order` and `TypeName` are relational-only and ignored.
- `[DbOwnsOne]` / `[DbOwnsMany]` are embedded as sub-documents.
- `[DbHasOne]` / `[DbHasMany]` are **not** mapped: MongoDB has no foreign keys, so the navigation is excluded. Store the related record's id as a plain property, or embed it with `[DbOwnsOne]`.
- `[DbIndex]` creates single or composite (`GroupId`) indexes with `Unique` and `IsDecendng`. `Name` and `FilterSql` are relational-only and ignored.
- The `[DbVersion]` property is the row version.

EF's automatic transactions are disabled, since MongoDB transactions require a replica set.

`MongoDbDataSourceBuilder<TData>` creates and deletes the database. `CreateTables` (and `UpdateTables`/`UpdateDatabase`) creates the missing collections and their indexes, and `DeleteTables` (also `DeleteSchema`) drops only this data source's collections. MongoDB has no schemas, so `CreateSchema` does nothing.

Navigations between records (`[DbHasOne]`/`[DbHasMany]`) aren't stored, because the provider has no joins; owned types are embedded in their owner. The `[DbVersion]` property is a concurrency token the data source increments on every save (MongoDB doesn't generate row versions), so saving a record changed elsewhere since it was read fails. Use a replica set: EF's MongoDB provider saves in transactions.

## Part of Gears.Framework

This library is one piece of [Gears.Framework](https://github.com/TernaryTech-io/Gears.Framework), a framework that simplifies working with data from multiple sources (files, databases and APIs) behind one CRUD-style API (`Fetch`, `Insert`, `Update`, `Upsert`, `Delete`, `AsQueryable`) with attribute-driven auto-configuration.

## Existing collections

A collection another application owns is read and written through `ExternalRecord` models, in
`ExistingDatabase` mode:

- `[DbTable("orders")]` names the collection, and the record's one `[Key]` property is its `_id`.
- `[DbColumn(TypeName = DbColumnAttribute.ObjectId)]` on a `string` key holds an ObjectId as its
  24 hex digits; it's made on insert. A whole-number key is the application's: MongoDB makes none.
- Embedded documents are `[DbOwnsOne]` and `[DbOwnsMany]` classes; `[DbColumn]` names apply inside
  them too, so the documents keep their own field names.
- Fields the model doesn't map are kept on update. A changed embedded document is written whole,
  so its unmapped fields aren't.

Targets `net10.0`. Early and actively evolving; APIs may change.

## License

See [LICENSE](https://github.com/TernaryTech-io/Gears.Data.MongoDb/blob/main/LICENSE).

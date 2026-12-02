using CK.Core;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CK.AppIdentity;

/// <summary>
/// Base class of all identity objects: <see cref="CK.AppIdentity.ApplicationIdentityService"/>,
/// <see cref="TenantDomainParty"/> and <see cref="RemoteParty"/>.
/// </summary>
public abstract class ApplicationIdentityParty : IParty
{
    readonly ApplicationIdentityService _appIdentityService;
    readonly PartyNames _names;
    readonly PartyFeatureConfiguration _features;
    readonly StoreFileSystem _store;
    readonly FileStore _sharedStore;
    object[] _featureObjects;
    PartyDescription _description;

    // The folders of a dynamic party are not created by its constructor: they are created by the agent
    // (see CreateFolders) once the new parties have been checked.
    // The root service is its own service: the store is given (its fields are not set yet).
    internal ApplicationIdentityParty( PartyNames names,
                                       PartyFeatureConfiguration features,
                                       StoreFileSystem store,
                                       bool isDynamic,
                                       ApplicationIdentityService? appIdentityService )
    {
        _appIdentityService = appIdentityService ?? (ApplicationIdentityService)this;
        _names = names;
        _features = features;
        _store = store;
        _featureObjects = Array.Empty<object>();
        _description = PartyDescription.Empty;
        _sharedStore = new FileStore( store,
                                      ApplicationIdentityService.ComputeSharedStorePath( store.Root, names.FullName ),
                                      createFolder: !isDynamic );
    }

    // The configuration of the features of this party (see ApplicationIdentityFeatureDriver).
    internal PartyFeatureConfiguration FeatureConfiguration => _features;

    // The file system of the store of the application.
    internal StoreFileSystem Store => _store;

    /// <summary>
    /// Creates the folders of this party's stores (and of its remotes for a tenant domain).
    /// IO errors are thrown.
    /// </summary>
    /// <param name="created">Collects the topmost directories that have been created.</param>
    internal virtual void CreateFolders( List<NormalizedPath> created )
    {
        if( _sharedStore.CreateFolder() is NormalizedPath p ) created.Add( p );
    }

    IApplicationIdentityService IParty.ApplicationIdentityService => _appIdentityService;

    /// <inheritdoc cref="IParty.ApplicationIdentityService"/>
    public ApplicationIdentityService ApplicationIdentityService => _appIdentityService;

    /// <inheritdoc />
    public string DomainName => _names.DomainName;

    /// <inheritdoc />
    public string EnvironmentName => _names.EnvironmentName;

    /// <inheritdoc />
    public string PartyName => _names.PartyName;

    /// <inheritdoc />
    public NormalizedPath FullName => _names.FullName;

    // The names of this party (the default domain and environment of its remotes for a local party).
    internal PartyNames Names => _names;

    /// <inheritdoc />
    public PartyDescription Description => _description;

    // Sets the description: returns the previous one, or null when it is the same.
    private protected PartyDescription? DoSetDescription( PartyDescription description )
    {
        Throw.CheckNotNullArgument( description );
        PartyDescription current;
        do
        {
            current = _description;
            if( current.Equals( description ) ) return null;
        }
        while( Interlocked.CompareExchange( ref _description, description, current ) != current );
        return current;
    }

    /// <inheritdoc />
    public IEnumerable<object> Features => _featureObjects;

    /// <inheritdoc />
    public void AddFeature( object feature )
    {
        Util.InterlockedAddUnique( ref _featureObjects, feature );
    }

    /// <inheritdoc />
    public T? GetFeature<T>()
    {
        // A plain loop: this is called on per-command paths.
        foreach( var f in _featureObjects )
        {
            if( f is T t ) return t;
        }
        return default;
    }

    /// <inheritdoc />
    public T GetRequiredFeature<T>()
    {
        var feature = GetFeature<T>();
        if( feature == null ) Throw.InvalidOperationException( $"Unable to find a feature '{typeof( T ).ToCSharpName()}' in '{FullName}'." );
        return feature;
    }

    /// <inheritdoc />
    public IFileStore SharedFileStore => _sharedStore;

    /// <summary>
    /// Called by the service from the stopping agent when the service is being disposed
    /// or when this party has been destroyed.
    /// </summary>
    /// <param name="monitor">The agent's monitor.</param>
    /// <param name="isDestroyed">This party is being destroyed.</param>
    internal virtual ValueTask OnShutdownOrDestroyedAsync( IActivityMonitor monitor, bool isDestroyed )
    {
        // The trash bins are purged with the retention, even when this party is destroyed: its folder is
        // shared by the applications that use the same store and the party may still be alive in them.
        PurgeTrashBins( monitor, _appIdentityService.TrashBinLimitUtc );
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Purges the trash bins of this party's stores.
    /// </summary>
    /// <param name="logger">The logger to use.</param>
    /// <param name="olderThanUtc">The trash time limit.</param>
    /// <returns>The number of deleted trashed files.</returns>
    internal virtual int PurgeTrashBins( IActivityLineEmitter logger, DateTime olderThanUtc ) => _sharedStore.PurgeTrashBin( logger, olderThanUtc );

    /// <inheritdoc cref="IParty.ToString"/>
    public override string ToString() => FullName;

}

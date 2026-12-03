using CK.Core;

namespace CK.AppIdentity;

/// <summary>
/// Where the store of the application is (see <see cref="AppIdentityResolution.Store"/>): resolved from the configuration
/// and the host without touching the file system. The run time creates the store (CK.AppIdentity), the build only checks
/// the configuration.
/// </summary>
/// <param name="Root">The store root path (fully qualified).</param>
/// <param name="IsPrivate">Whether the store is private (owner-only) or shared (its permissions are managed by the operator).</param>
/// <param name="IsRelative">
/// Whether the store has been configured with a relative path (resolved against the content root of the host): it is a
/// folder of the application, private.
/// </param>
/// <param name="IsDevStore">
/// Whether the store is the "#Dev/Store" of a development solution (not configured, the host is in Development): its
/// "#Dev" folder is created with the store.
/// </param>
public sealed record StoreLocation( NormalizedPath Root, bool IsPrivate, bool IsRelative, bool IsDevStore );

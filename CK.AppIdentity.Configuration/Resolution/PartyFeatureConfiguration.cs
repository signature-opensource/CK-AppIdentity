using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.AppIdentity;

/// <summary>
/// The configuration of the features of a party: its anchor (its own section, even missing, with its lookup parents),
/// its own feature keys (the slots of its model) and the "Defaults" above it. The nearest declaration of a feature wins,
/// a configuration model is read key by key along the levels.
/// <para>
/// The readings feed the access tracker of the application: at the end of the start, the values of the "Defaults" that
/// nobody read are reported.
/// </para>
/// </summary>
sealed class PartyFeatureConfiguration
{
    readonly ImmutableConfigurationSection _anchor;
    readonly ConfigurationSlots _own;
    readonly ConfigurationAccessTracker _tracker;

    public PartyFeatureConfiguration( ImmutableConfigurationSection anchor, ConfigurationSlots own, ConfigurationAccessTracker tracker )
    {
        _anchor = anchor;
        _own = own;
        _tracker = tracker;
        // The assemblies have been resolved with the party (along the "Defaults"): what they read is accessed.
        foreach( var (s, _) in anchor.ResolveAllSectionWithDistance( "Assemblies" ) ) tracker.Track( s );
        foreach( var (s, _) in anchor.ResolveAllSectionWithDistance( "DefaultAssembly" ) ) tracker.Track( s );
    }

    /// <summary>
    /// Gets the anchor of the readings: the own section of the party (even missing).
    /// </summary>
    public ImmutableConfigurationSection Anchor => _anchor;

    /// <summary>
    /// Gets the configuration path of the party.
    /// </summary>
    public string Path => _anchor.Path;

    /// <summary>
    /// Gets the access tracker of the application.
    /// </summary>
    public ConfigurationAccessTracker Tracker => _tracker;

    /// <summary>
    /// Gets the own feature keys of the party (its other keys are its model's).
    /// </summary>
    public IEnumerable<string> OwnKeys => _own.Keys;

    /// <summary>
    /// Gets the feature keys of the party: its own ones, then the top-level keys of the "Defaults" above it (the nearest
    /// first), each key once.
    /// </summary>
    /// <returns>The keys.</returns>
    public IEnumerable<string> GetFeatureKeys()
    {
        var defaults = _anchor.LookupAllSectionWithDistance( ConfigurationSectionExtension.DefaultsKey )
                              .Where( d => d.Item2 > 0 )
                              .Reverse()
                              .SelectMany( d => d.Item1.GetChildren() )
                              .Select( c => c.Key );
        return _own.Keys.Concat( defaults ).Distinct( StringComparer.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Gets an own feature key of the party.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>The section or null.</returns>
    public ImmutableConfigurationSection? TryGetOwn( string key ) => _own.TryGetSlot( key );

    /// <summary>
    /// Gets the nearest declaration of a feature: its own key, then the one of the nearest "Defaults" above the party.
    /// A declaration that is a value (true or false) is accessed; a section is accessed by the reading of its keys.
    /// </summary>
    /// <param name="featureName">The key of the feature.</param>
    /// <returns>The declaration or null.</returns>
    public ImmutableConfigurationSection? GetDeclaration( string featureName )
    {
        foreach( var l in ConfigurationModelReader.GetSectionAndDefaults( _anchor, featureName, allowDefaults: true ) )
        {
            if( l == null ) continue;
            if( !l.GetChildren().Any() ) _tracker.Track( l );
            return l;
        }
        return null;
    }

    /// <summary>
    /// Gets whether a feature is allowed: its nearest declaration is not false, or there is no declaration and the feature
    /// is allowed by default.
    /// </summary>
    /// <param name="featureName">The key of the feature.</param>
    /// <param name="isAllowedByDefault">Whether the feature is opt-out.</param>
    /// <returns>True when the feature is allowed.</returns>
    public bool IsAllowedFeature( string featureName, bool isAllowedByDefault )
    {
        return GetDeclaration( featureName ) is { } s
                ? !(s.Value != null && string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase ))
                : isAllowedByDefault;
    }

    /// <summary>
    /// Gets the sections of a feature at every level, the nearest first (null where a level has none, or only declares it
    /// by a value).
    /// </summary>
    /// <param name="featureName">The key of the feature.</param>
    /// <returns>The levels.</returns>
    public IReadOnlyList<ImmutableConfigurationSection?> GetLevels( string featureName )
    {
        return ConfigurationModelReader.GetSectionAndDefaults( _anchor, featureName, allowDefaults: true )
                                       .Select( s => s != null && (s.Value == null || s.GetChildren().Any()) ? s : null )
                                       .ToArray();
    }

    /// <summary>
    /// Gets the sections of a path below a feature at every level, the nearest first (null where a level has none).
    /// </summary>
    /// <param name="featureName">The key of the feature.</param>
    /// <param name="path">The path below the feature's section.</param>
    /// <returns>The levels.</returns>
    public IReadOnlyList<ImmutableConfigurationSection?> GetSections( string featureName, string path )
    {
        return ConfigurationModelReader.GetSectionAndDefaults( _anchor, $"{featureName}:{path}", allowDefaults: true );
    }

    /// <summary>
    /// Reads the configuration model of a feature, key by key along the levels (the accesses are tracked).
    /// </summary>
    /// <param name="monitor">The monitor that receives the messages. Null to discard them.</param>
    /// <param name="description">The model.</param>
    /// <param name="featureName">The key of the feature.</param>
    /// <param name="reservedKeys">The keys of the section that are not the model's (the options).</param>
    /// <param name="lenient">True when the configuration is not strict.</param>
    /// <returns>The model or null on error.</returns>
    public object? ReadModel( IActivityMonitor? monitor,
                              ConfigurationModelDescription description,
                              string featureName,
                              IEnumerable<string>? reservedKeys,
                              bool lenient )
    {
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        var result = ConfigurationModelReader.TryRead( description, _anchor, featureName, collector, allowDefaults: true, _tracker, reservedKeys, lenient );
        if( monitor != null ) collector.DumpLogs( monitor );
        return result;
    }

    public override string ToString() => _anchor.Path;
}

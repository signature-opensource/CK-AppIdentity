using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// The resolved names of a party: its domain, party and environment names and its full name.
/// </summary>
/// <param name="DomainName">The domain name ("External" for an external party).</param>
/// <param name="PartyName">The party name (with its leading '$').</param>
/// <param name="EnvironmentName">The environment name.</param>
public readonly record struct PartyNames( string DomainName, string PartyName, string EnvironmentName )
{
    /// <summary>
    /// Gets the full name: <c>"{DomainName}/{PartyName}/{EnvironmentName}"</c>.
    /// </summary>
    public NormalizedPath FullName => $"{DomainName}/{PartyName}/{EnvironmentName}";

    enum NameKind
    {
        Domain,
        Party,
        Env
    }

    static readonly string[] _names = ["DomainName", "PartyName", "EnvironmentName"];

    static readonly string[] _nameSyntaxes =
    [
        $"must be a case sensitive identifier or path of identifiers not longer than {CoreApplicationIdentity.DomainNameMaxLength}, "
        + $"no leading or trailing '/' and no double '//' are allowed. Identifier should use PascalCase convention if possible and must "
        + $"only contain 'A'-'Z', 'a'-'z', '0'-'9', '-' and '_' characters and must not start with a digit, and not start or end with '_' or '-'.",

        $"should use PascalCase convention if possible and must only contain 'A'-'Z', 'a'-'z', '0'-'9', '-' and '_' characters and "
        + $"must not start with a digit, and not start or end with '_' or '-' or be longer than {CoreApplicationIdentity.PartyNameMaxLength}.",

        $"must start with a '#', should use PascalCase convention if possible and must only contain 'A'-'Z', 'a'-'z', '0'-'9', '-' and '_'  "
        + $"or be longer than {CoreApplicationIdentity.EnvironmentNameMaxLength}."
    ];

    /// <summary>
    /// Reads the names written by a party (its "FullName", or its "DomainName", "PartyName" and "EnvironmentName"), with
    /// their defaults. Every error is logged.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="path">The path of the party, for the messages.</param>
    /// <param name="fullName">The written "FullName".</param>
    /// <param name="domainName">The written "DomainName".</param>
    /// <param name="partyName">The written "PartyName".</param>
    /// <param name="environmentName">The written "EnvironmentName".</param>
    /// <param name="defaultDomainName">The default domain name (null: required).</param>
    /// <param name="defaultPartyName">The default party name (null: required).</param>
    /// <param name="defaultEnvironmentName">The default environment name (null: required).</param>
    /// <param name="names">The names (error names on error).</param>
    /// <returns>True on success, false on error.</returns>
    public static bool TryRead( IActivityMonitor monitor,
                                string path,
                                string? fullName,
                                string? domainName,
                                string? partyName,
                                string? environmentName,
                                string? defaultDomainName,
                                string? defaultPartyName,
                                string? defaultEnvironmentName,
                                out PartyNames names )
    {
        string d, p, e;
        bool success;
        if( fullName != null )
        {
            success = ReadFromFullName( monitor, path, fullName, domainName, partyName, environmentName, defaultPartyName, defaultEnvironmentName, out d, out p, out e );
        }
        else
        {
            // No shortcut operators here to collect all the errors.
            success = ReadName( monitor, path, NameKind.Domain, domainName, defaultDomainName, out d )
                      & ReadName( monitor, path, NameKind.Party, partyName, defaultPartyName, out p )
                      & ReadName( monitor, path, NameKind.Env, environmentName, defaultEnvironmentName, out e );
        }
        if( p.Length > 0 && p[0] != '$' ) p = '$' + p;
        names = new PartyNames( d, p, e );
        return success;
    }

    static bool ReadFromFullName( IActivityMonitor monitor,
                                  string path,
                                  string fullName,
                                  string? domainName,
                                  string? partyName,
                                  string? environmentName,
                                  string? defaultPartyName,
                                  string? defaultEnvironmentName,
                                  out string d,
                                  out string p,
                                  out string e )
    {
        if( !CoreApplicationIdentity.TryParseFullName( fullName, out var pd, out var pp, out var pe ) )
        {
            monitor.Error( $"Invalid '{path}:FullName'. '{fullName}' is not a valid party full name." );
            d = "error";
            p = "$error";
            e = "#error";
            return false;
        }
        bool success = true;
        if( pp == null )
        {
            success &= ReadName( monitor, path, NameKind.Party, partyName, defaultPartyName, out pp );
        }
        else if( partyName != null )
        {
            monitor.Error( $"'{path}:PartyName' cannot be used when '{path}:FullName' defines it." );
            success = false;
        }
        if( pe == null )
        {
            success &= ReadName( monitor, path, NameKind.Env, environmentName, defaultEnvironmentName, out pe );
        }
        else if( environmentName != null )
        {
            monitor.Error( $"'{path}:EnvironmentName' cannot be used when '{path}:FullName' defines it." );
            success = false;
        }
        if( domainName != null )
        {
            monitor.Error( $"'{path}:DomainName' cannot be used when '{path}:FullName' is defined." );
            success = false;
        }
        success &= NormalizeDomainName( monitor, pd, out d );
        p = pp;
        e = NormalizeEnvironmentName( pe );
        return success;
    }

    static bool ReadName( IActivityMonitor monitor, string path, NameKind kind, string? n, string? defaultName, out string name )
    {
        var k = _names[(int)kind];
        if( n == null )
        {
            if( defaultName == null )
            {
                monitor.Error( $"Configuration '{path}:{k}' is required." );
                return ErrorName( kind, out name );
            }
            // Defaults come from code, from the level or from the host (the IHostEnvironment.ApplicationName is
            // typically an assembly name like "Acme.Service"): they are checked like configured names.
            if( !IsValid( kind, defaultName ) )
            {
                monitor.Error( $"Configuration '{path}:{k}' must be defined: its default value '{defaultName}' is invalid. It {_nameSyntaxes[(int)kind]}" );
                return ErrorName( kind, out name );
            }
            n = defaultName;
        }
        else if( !IsValid( kind, n ) )
        {
            monitor.Error( $"Invalid '{path}:{k}'. It {_nameSyntaxes[(int)kind]}" );
            return ErrorName( kind, out name );
        }
        if( kind == NameKind.Domain )
        {
            return NormalizeDomainName( monitor, n, out name );
        }
        name = kind == NameKind.Env ? NormalizeEnvironmentName( n ) : n;
        return true;

        static bool IsValid( NameKind kind, string n ) => kind switch
        {
            NameKind.Domain => CoreApplicationIdentity.IsValidDomainName( n ),
            NameKind.Party => n.Length > 0 && CoreApplicationIdentity.IsValidPartyName( n ),
            NameKind.Env => CoreApplicationIdentity.IsValidEnvironmentName( n ),
            _ => Throw.NotSupportedException<bool>()
        };

        static bool ErrorName( NameKind kind, out string name )
        {
            name = kind switch { NameKind.Party => "$error", NameKind.Env => "#error", _ => "error" };
            return false;
        }
    }

    /// <summary>
    /// Normalizes an environment name: "#Development" is "#Dev" (as the CoreApplicationIdentity.Builder.EnvironmentName).
    /// </summary>
    /// <param name="environmentName">The environment name.</param>
    /// <returns>The normalized name.</returns>
    public static string NormalizeEnvironmentName( string environmentName )
    {
        return environmentName.Equals( "#Development", StringComparison.OrdinalIgnoreCase )
                ? CoreApplicationIdentity.DefaultEnvironmentName
                : environmentName;
    }

    // "External" and "Undefined" (the CoreApplicationIdentity.DefaultDomainName) denote an external system:
    // they are normalized to "External" and can't have sub domains. Only the whole first segment is considered:
    // "ExternalPartners" is a regular domain.
    static bool NormalizeDomainName( IActivityMonitor monitor, string domainName, out string normalized )
    {
        var firstSegment = domainName.AsSpan( 0, domainName.IndexOf( '/' ) is var idx && idx >= 0 ? idx : domainName.Length );
        if( firstSegment.Equals( AppIdentityConfiguration.ExternalDomainName, StringComparison.OrdinalIgnoreCase )
            || firstSegment.Equals( CoreApplicationIdentity.DefaultDomainName, StringComparison.OrdinalIgnoreCase ) )
        {
            if( firstSegment.Length < domainName.Length )
            {
                monitor.Error( $"Domain name '{domainName}' cannot start with \"{firstSegment}\". This denotes an \"External\" system where domains don't apply." );
                normalized = "error";
                return false;
            }
            normalized = AppIdentityConfiguration.ExternalDomainName;
            return true;
        }
        normalized = domainName;
        return true;
    }
}

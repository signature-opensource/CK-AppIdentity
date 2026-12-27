using CK.Core;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The requirements of the options of the party components, read once for the generated directory and for the build time
/// checks: the non optional <c>[Requires&lt;T&gt;]</c> of an option (T: an option of any owner, a feature) and the non
/// optional <c>[RequiredBy&lt;T&gt;]</c> to another option (T requires it).
/// </summary>
static class PartyOptionRequirements
{
    /// <summary>
    /// Reads the requirements of the options. A cycle is an error.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="options">The options of the App.</param>
    /// <returns>The required types of each option (in the order of their declarations), null on error (errors are logged).</returns>
    internal static Dictionary<Type, List<Type>>? Read( IActivityMonitor monitor, IReadOnlyCollection<ICachedType> options )
    {
        var result = options.ToDictionary( o => o.Type, o => new List<Type>() );
        bool success = true;
        foreach( var o in options )
        {
            // The reader of the ResourceSpace: the rules of the topology.
            var collector = new Collector( result, o.Type );
            success &= ResPackageRelationReader.Read( monitor, o, ref collector );
        }
        if( !success ) return null;
        // The options of an owner are ordered by their ResourceSpace (that refuses the cycles), the ones of different
        // owners are not.
        var done = new HashSet<Type>();
        var path = new List<Type>();
        foreach( var o in options )
        {
            if( !CheckNoCycle( o.Type ) ) return null;
        }
        return result;

        bool CheckNoCycle( Type t )
        {
            if( done.Contains( t ) ) return true;
            var start = path.IndexOf( t );
            if( start >= 0 )
            {
                monitor.Error( $"The options '{path.Skip( start ).Append( t ).Select( o => o.ToCSharpName() ).Concatenate( "' requires '" )}': a cycle." );
                return false;
            }
            path.Add( t );
            foreach( var r in result[t] )
            {
                if( result.ContainsKey( r ) && !CheckNoCycle( r ) ) return false;
            }
            path.RemoveAt( path.Count - 1 );
            done.Add( t );
            return true;
        }
    }

    readonly struct Collector : IResPackageRelationVisitor
    {
        readonly Dictionary<Type, List<Type>> _result;
        readonly Type _option;

        public Collector( Dictionary<Type, List<Type>> result, Type option )
        {
            _result = result;
            _option = option;
        }

        public void OnPackage( IActivityMonitor monitor, ResPackageDescriptor.Ref package ) { }

        public void OnRelation( IActivityMonitor monitor, ResRelationKind kind, ResPackageDescriptor.Ref target )
        {
            if( target.IsOptional || target.AsType is not { } t ) return;
            if( kind == ResRelationKind.Requires ) Add( _option, t );
            else if( kind == ResRelationKind.RequiredBy && _result.ContainsKey( t ) ) Add( t, _option );
        }

        void Add( Type option, Type required )
        {
            var list = _result[option];
            if( !list.Contains( required ) ) list.Add( required );
        }
    }
}

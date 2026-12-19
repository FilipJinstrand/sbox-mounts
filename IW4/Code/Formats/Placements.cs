using System.Globalization;
using System.Text.RegularExpressions;

namespace IW4;

internal sealed partial class Zone
{
	internal record Placement( string Name, System.Numerics.Vector3 Position, System.Numerics.Vector3 Angles );

	// Script models describe the intact scenery. Triggers, brush models and mission
	// objectives are handled by the original game's scripts and have no prop here.
	internal IEnumerable<Placement> ScriptModels( Catalog catalog ) => Placements( catalog, "script_model" );

	internal IEnumerable<Placement> DeathmatchSpawns( Catalog catalog ) => Placements( catalog, "mp_dm_spawn" );

	IEnumerable<Placement> Placements( Catalog catalog, string entityClass )
	{
		int marker = Data.AsSpan( catalog.Map.End ).IndexOf( "\"classname\""u8 );
		if ( marker < 0 )
		{
			yield break;
		}

		int start = Array.LastIndexOf( Data, (byte)0, catalog.Map.End + marker ) + 1;
		string entities = ReadString( start, 4 * 1024 * 1024 );
		var available = entityClass == "script_model"
			? catalog.Models.Where( x => x.SurfaceOffset != 0 ).Select( x => x.Name ).ToHashSet()
			: null;
		var field = new Regex( "\"(classname|model|origin|angles)\"\\s*\"([^\"]*)\"" );
		foreach ( var entity in entities.Split( '}' ) )
		{
			if ( !entity.Contains( entityClass, StringComparison.Ordinal ) )
			{
				continue;
			}

			var fields = new Dictionary<string, string>();
			foreach ( Match match in field.Matches( entity ) )
			{
				fields[match.Groups[1].Value] = match.Groups[2].Value;
			}

			string name = fields.GetValueOrDefault( "model" );
			if ( fields.GetValueOrDefault( "classname" ) != entityClass ||
				available != null && !available.Contains( name ) ||
				!TryVector( fields.GetValueOrDefault( "origin" ), out var position ) ||
				!TryVector( fields.GetValueOrDefault( "angles", "0 0 0" ), out var angles ) )
			{
				continue;
			}
			yield return new( name, position, angles );
		}
	}

	static bool TryVector( string text, out System.Numerics.Vector3 result )
	{
		result = default;
		var parts = text?.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts?.Length != 3 )
		{
			return false;
		}

		for ( int i = 0; i < 3; i++ )
		{
			if ( !float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float value )
				|| !float.IsFinite( value ) || Math.Abs( value ) > 100000 )
			{
				return false;
			}
			result[i] = value;
		}
		return true;
	}

	// Draw instances and dynamic entities each have a pointer table. Inline models
	// follow it in slot order. Other entries refer to a slot in either table.
	internal record Instance( Prop Model, int Offset, bool Dynamic );

	internal IEnumerable<Instance> Instances( Catalog catalog )
	{
		var map = catalog.Map;
		var models = catalog.Models.Where( x => x.At >= map.End ).ToArray();
		var references = new Dictionary<long, Prop>();
		int count = ReadInt32( map.Header + 664 );
		int next = 0;

		foreach ( var row in ReadTable( map.Instances, count, 88, 56, false ) )
		{
			yield return row;
		}

		if ( next >= models.Length )
		{
			yield break;
		}

		const int stride = 112;
		int end = models[next].At;
		int start = end;
		while ( start - stride >= map.End && IsDynamicEntity( start - stride ) )
		{
			start -= stride;
		}

		if ( start < end )
		{
			foreach ( var row in ReadTable( start, (end - start) / stride, stride, 32, true ) )
			{
				yield return row;
			}
		}

		IEnumerable<Instance> ReadTable( int start, int count, int stride, int field, bool dynamic )
		{
			var slots = new Dictionary<int, Prop>();
			var addresses = new List<long>();
			for ( int i = 0; i < count; i++ )
			{
				long link = ReadInt64( start + i * stride + field );
				if ( link == -1 && next < models.Length )
				{
					slots[i] = models[next++];
				}
				else if ( link > 0 && !references.ContainsKey( link ) )
				{
					addresses.Add( link );
				}
			}

			var links = addresses.GroupBy( x => x % stride ).MaxBy( g => g.Count() );
			if ( links != null && slots.Count > 0 )
			{
				long lowest = links.Min();
				var offsets = links.Distinct().Select( x => (x - lowest) / stride ).Where( x => x < count ).ToArray();
				int first = slots.Keys.Take( 32 ).MaxBy( i => offsets.Count( d => slots.ContainsKey( i + (int)d ) ) );
				foreach ( var (index, model) in slots )
				{
					references.TryAdd( lowest + (index - first) * stride, model );
				}
			}

			for ( int i = 0; i < count; i++ )
			{
				int offset = start + i * stride;
				long link = ReadInt64( offset + field );
				var model = link == -1 ? slots.GetValueOrDefault( i ) : references.GetValueOrDefault( link );
				if ( model != null && model.SurfaceOffset != 0 )
				{
					yield return new( model, offset, dynamic );
				}
			}
		}
	}

	bool IsDynamicEntity( int offset )
	{
		if ( ReadInt32( offset ) is < 0 or > 5 || ReadInt64( offset + 32 ) is not (-1 or >= 0x30000001 and < 0x40000000) )
		{
			return false;
		}

		float lengthSquared = 0;
		for ( int i = 0; i < 4; i++ )
		{
			float axis = ReadFloat( offset + 4 + i * 4 );
			lengthSquared += axis * axis;
		}
		return Math.Abs( lengthSquared - 1 ) < 0.001f;
	}
}

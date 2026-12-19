namespace IW4;

public sealed partial class MW2Mount
{
	readonly HashSet<string> _imageNames = new( StringComparer.OrdinalIgnoreCase );
	readonly object _zoneLock = new();
	readonly List<(string Key, Zone Reader)> _recent = new();
	const string ZonePath = "zone/english/";

	Zone GetZone( string name )
	{
		lock ( _zoneLock )
		{
			var item = _recent.Find( x => x.Key == name );
			if ( item.Reader == null )
			{
				var zone = Zone.Open( _files.OpenRead( ZonePath + name + ".ff" ) );
				if ( name != "localized_common_mp" )
				{
					zone.Scan( name );
				}

				item = (name, zone);
			}
			else
			{
				_recent.Remove( item );
			}

			_recent.Insert( 0, item );
			// Limit the number of uncompressed zones retained across requests.
			if ( _recent.Count > 3 )
			{
				_recent.RemoveAt( 3 );
			}

			return item.Reader;
		}
	}

	sealed record ZoneIndex( Zone.Catalog Catalog, Dictionary<int, ModelPalette> Palettes,
		List<SoundRecord> Sounds, Dictionary<string, int> Definitions );

	ZoneIndex IndexZone( string name )
	{
		try
		{
			var zone = Zone.Open( _files.OpenRead( ZonePath + name + ".ff" ) );
			var catalog = zone.Scan( name );
			var palettes = IndexColors( zone, catalog );
			catalog.Anims.RemoveAll( animation =>
			{
				try
				{
					zone.Decode( animation, verify: true );
					return false;
				}
				catch ( Exception ex ) when ( Zone.IsInvalidRecord( ex ) )
				{
					return true;
				}
			} );
			var definitions = name == "common_mp" ? WeaponDefinitions( zone ) : null;
			return new ZoneIndex( catalog, palettes, IndexSounds( zone ), definitions );
		}
		catch ( Exception ex ) when ( Zone.IsInvalidRecord( ex ) || ex is IOException )
		{
			Log.Warning( $"Skipped {name}: {ex.Message}" );
			return null;
		}
	}

	void RegisterZones( MountContext context, HashSet<string> paths )
	{
		var list = _files.FindFile( ZonePath, "*.ff", false )
			.Select( System.IO.Path.GetFileNameWithoutExtension )
			.Where( n => n == "common_mp" || n.StartsWith( "mp_" ) && !n.EndsWith( "_load" ) && !n.Contains( "playlists" ) )
			.Where( n => n.All( ch => char.IsAsciiLetterOrDigit( ch ) || ch == '_' ) )
			.Distinct().Order( StringComparer.Ordinal ).ToArray();

		// Bound peak memory to two concurrent scans. Register on the calling
		// thread in filename order, independently of worker completion order.
		const int workers = 2;
		var zones = new ZoneIndex[list.Length];
		Sandbox.Utility.Parallel.For( 0, workers, worker =>
		{
			for ( int i = worker; i < list.Length; i += workers )
			{
				zones[i] = IndexZone( list[i] );
			}
		} );

		var available = zones.Where( z => z != null ).ToArray();
		ResolveSharedImages( available.Select( z => z.Palettes ) );
		int models = 0, maps = 0, clips = 0, sounds = 0;
		foreach ( var zone in available )
		{
			var catalog = zone.Catalog;
			sounds += RegisterSounds( context, catalog.Name, zone.Sounds, paths );
			var names = new HashSet<string>();
			foreach ( var model in catalog.Models )
			{
				if ( model.SurfaceOffset == 0 || !names.Add( model.Name ) )
				{
					continue;
				}

				var colors = zone.Palettes.GetValueOrDefault( model.At )?.Colors ?? new();
				context.Add( ResourceType.Model, $"models/{catalog.Name}/{model.Name}", new PropLoader( this, catalog, model, colors ) );
				models++;
			}
			names.Clear();
			foreach ( var anim in catalog.Anims )
			{
				if ( !names.Add( anim.Name ) )
				{
					continue;
				}

				context.Add( ResourceType.AnimationClip, $"animations/{catalog.Name}/{anim.Name}", new MotionLoader( this, catalog, anim ) );
				clips++;
			}
			if ( catalog.Name == "common_mp" )
			{
				RegisterWeapons( context, catalog, zone.Palettes, zone.Definitions );

				if ( _files.FileExists( ZonePath + "localized_common_mp.ff" ) )
				{
					try
					{
						var audio = GetZone( "localized_common_mp" );
						sounds += RegisterSounds( context, "localized_common_mp", IndexSounds( audio ), paths );
					}
					catch ( Exception ex ) when ( Zone.IsInvalidRecord( ex ) || ex is IOException )
					{
						Log.Warning( $"MW2 player audio unavailable: {ex.Message}" );
					}
				}
			}
			if ( catalog.Map == null )
			{
				continue;
			}

			context.Add( ResourceType.Model, $"world/{catalog.Name}", new WorldLoader( this, catalog ) { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.Scene, $"maps/{catalog.Name}", new MapLoader( this, catalog ) );
			maps++;
		}
		RegisterPlayers( context, available );
		Log.Info( $"MW2 zones: {maps} scenes, {models} models, {clips} clips, {sounds} zone sounds" );
	}

	sealed class MotionLoader( MW2Mount owner, Zone.Catalog catalog, Zone.Motion record ) : ResourceLoader<MW2Mount>
	{
		protected override object Load()
		{
			var pose = owner.GetZone( catalog.Name ).Decode( record );
			var skeletonBuilder = new Sandbox.Animation.SkeletonBuilder();
			var unique = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( string name in pose.Names )
			{
				skeletonBuilder.AddBone( unique.Add( name ) ? name : name + "_" + skeletonBuilder.BoneCount, Transform.Zero, null );
			}

			if ( pose.Travel != null )
			{
				skeletonBuilder.AddBone( "iw4_motion", Transform.Zero, null );
			}

			var skeleton = skeletonBuilder.Create( Path + ".vanmgrphskel" );
			var clipBuilder = new Sandbox.Animation.ClipBuilder { Skeleton = skeleton, FrameRate = pose.Rate };
			var frame = new Transform[skeletonBuilder.BoneCount];
			for ( int f = 0; f < pose.Frames; f++ )
			{
				for ( int i = 0; i < pose.Names.Length; i++ )
				{
					frame[i] = Key( pose, f * pose.Names.Length + i );
				}

				if ( pose.Travel != null )
				{
					var v = pose.Travel[f];
					var q = pose.Turn[f];
					frame[^1] = new Transform( new Vector3( v.X, v.Y, v.Z ), new Rotation( q.X, q.Y, q.Z, q.W ) );
				}
				clipBuilder.AddFrame( frame );
			}
			return clipBuilder.Create( Path );
		}
	}

	static Transform Key( Zone.Pose pose, int i )
	{
		var q = pose.Quats[i];
		var p = pose.Positions[i];
		return new Transform( new Vector3( p.X, p.Y, p.Z ), new Rotation( q.X, q.Y, q.Z, q.W ) );
	}

	static Vector3 Vec( Zone zone, int p ) => new( zone.ReadFloat( p ), zone.ReadFloat( p + 4 ), zone.ReadFloat( p + 8 ) );
}

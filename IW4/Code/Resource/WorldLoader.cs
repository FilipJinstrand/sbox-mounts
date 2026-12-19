namespace IW4;

public sealed partial class MW2Mount
{
	sealed class WorldLoader( MW2Mount owner, Zone.Catalog catalog ) : ResourceLoader<MW2Mount>
	{
		static bool IsOverlay( int sort, string name )
		{
			// These effects require additive lighting or a depth-aware pass.
			// A solid replacement would also block traces through doorways.
			if ( name is "wc/atmos_particles_dust" or "wc/ch_godray01" or "wc/ch_hotspot01" or "wc/com_ray1" or "wc/light_godray_dim"
				|| name.StartsWith( "wc/hdrportal_" ) )
			{
				return true;
			}

			// The murk pass covers the same triangles as the visible water.
			if ( name is "wc/water_murkiness_green" or "wc/night_water_mud_murkiness" )
			{
				return true;
			}

			// Stained concrete and stainless steel are solid walls and trim.
			// Only the separately sorted stains need to be suppressed.
			if ( name.EndsWith( "_dec" ) || name.Contains( "decal" ) || sort > 1 && name.Contains( "stain" ) || name.Contains( "foam" ) )
			{
				return true;
			}

			return sort switch
			{
				2 or 34 => true,
				>= 6 and <= 16 => !name.Contains( "water" ) && !name.Contains( "fence" ),
				>= 24 and <= 28 => !name.Contains( "glass" ),
				_ => false
			};
		}

		const string GroundShader = "shaders/mw2_ground.shader";

		static readonly string[] GroundLayers =
		[
			"dirt", "ground", "grass", "rock_", "snow_", "gravel_", "rubble",
			"asphalt", "streetlines", "concrete_cracks", "concrete_core",
			"deadleaves", "wood_chips", "me_trash", "mud_track"
		];

		// IW4 uses the same sort range for terrain, stains and effects.
		// The white road wear mask is not a diffuse texture.
		static bool IsGroundLayer( int sort, string name )
		{
			return sort is >= 6 and <= 16 && name != "wc/asphalt_traffic_wear_stripe_dec"
				&& GroundLayers.Any( name.Contains );
		}

		Material CreateTerrainMaterial( Material surface, int materialIndex, bool multiply )
		{
			var terrain = Material.Create( $"mw2_blend_{catalog.Name}_{materialIndex}", GroundShader );
			var texture = surface.GetTexture( "g_tColor" );
			terrain.Set( "g_tColor", texture );
			terrain.Set( "Color", texture );
			terrain.SetFeature( "Multiply", multiply ? 1 : 0 );
			return terrain;
		}

		protected override object Load()
		{
			var zone = owner.GetZone( catalog.Name );
			var map = catalog.Map;
			int header = map.Header;
			var builder = Model.Builder.WithName( Path );
			int vertexCount = zone.ReadInt32( header + 192 );
			int indexCount = zone.ReadInt32( header + 240 );
			int surfaceCount = zone.ReadInt32( header + 16 );
			int materialCount = zone.ReadInt32( header + 388 );

			var positions = new Vector3[vertexCount];
			var collision = new List<int>( indexCount );
			var surfaces = new List<byte>();
			var faceMaterials = new List<byte>( indexCount / 3 );
			AddImpactSurfaces( builder );
			for ( int i = 0; i < vertexCount; i++ )
			{
				positions[i] = Vec( zone, map.VertexOffset + i * 44 );
				if ( !float.IsFinite( positions[i].Length ) )
				{
					throw new InvalidDataException( "Invalid world vertex" );
				}
			}
			var colorMaps = new List<string>();
			var banners = new HashSet<int>();
			var overlays = new HashSet<int>();
			var terrain = new Dictionary<int, (int Sort, bool Multiply)>();
			var baseColors = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var water = new HashSet<int>();
			var lake = new HashSet<int>();
			var ocean = new HashSet<int>();
			var tints = new Dictionary<int, Vector3>();
			var images = new Dictionary<long, string>();
			foreach ( var record in zone.WorldMaterials( map, images ) )
			{
				int i = record.NameOffset;
				string name = zone.ReadString( i );
				int tint = record.Color.TintOffset;
				if ( tint != 0 )
				{
					var rgb = Vec( zone, tint );
					if ( float.IsFinite( rgb.Length ) && rgb.Length > 0 && rgb.Length < 4 && rgb != Vector3.One )
					{
						tints[colorMaps.Count] = rgb;
					}
				}

				if ( name == "wc/banner_hand_militia" )
				{
					banners.Add( colorMaps.Count );
				}

				int sort = zone.Data[i - 111];
				// Overlay layers need a separate blend operation and depth bias.
				if ( IsOverlay( sort, name ) )
				{
					overlays.Add( colorMaps.Count );
				}

				var key = record.Color.Image;
				// Split-log colors use wavelet compression. Prefer an installed
				// DXT log texture over an unrelated image from the material scan.
				if ( key is "wood_split_log_brown_col" or "wood_split_log_gray_col" or "wood_split_log_dark_col"
					&& !owner._imageNames.Contains( key ) && owner._imageNames.Contains( "com_wood_log_col" ) )
				{
					key = "com_wood_log_col";
				}
				if ( key == null || !owner.IsMaterialImage( key ) )
				{
					key = owner.ColorMap( zone, i + name.Length + 1, map.SurfaceOffset );
				}
				// The solid blue image feeds IW4's water shader. A standard material
				// needs a surface texture instead of that shader input.
				if ( key == "case64blue" && name.Contains( "water" ) )
				{
					// Some maps put the entire sea on a layer named as a decal.
					if ( name.EndsWith( "_water_dec" ) )
					{
						key = "water_ocean_solid_scrolling_col";
						overlays.Remove( colorMaps.Count );
						ocean.Add( colorMaps.Count );
					}
					else if ( name is "wc/estate_water" or "wc/water_mp_estate" )
					{
						// Use a continuous projection across the shallow and deep sections.
						lake.Add( colorMaps.Count );
						key = "water_ocean_solid_scrolling_col";
					}
					else
					{
						key = "water_stream_rolling_col";
						water.Add( colorMaps.Count );
					}
				}
				// Distortion can be named on the texture alone, as in the
				// Underpass stream and Checkpoint pool.
				if ( name.Contains( "water" ) && (name.EndsWith( "_dist" ) || key?.EndsWith( "_dist" ) == true) )
				{
					overlays.Add( colorMaps.Count );
				}

				var root = name[3..].Replace( "_flat", "" ).Replace( "_dblface", "" );
				if ( root.EndsWith( "_dec" ) )
				{
					root = root[..^4];
				}
				// Flat walls and decals can refer back to the material that
				// introduced their color image instead of embedding another one.
				if ( (key == null || name.EndsWith( "_dec" )) && baseColors.TryGetValue( root, out var shared ) )
				{
					key = shared;
				}

				if ( key == null )
				{
					key = root switch
					{
						"ch_ground_dirt3_decal" => baseColors.GetValueOrDefault( "ch_ground_dirt03" ),
						"com_glass_clear" => "glass_clear_col",
						"me_cargocontainergreen_roof" => "me_cargocontainergreen_ext_roof_col",
						"fiberglass_rain_collection_blue" => "fiberglass_rain_collection01_col",
						_ => null
					};
				}

				if ( key == null )
				{
					key = new[] { root + "_col", root + "_c", root, root + "_color" }.FirstOrDefault( owner._imageNames.Contains );
				}

				// These masks use white for untouched metal, pavement and tile.
				bool multiply = name == "wc/grime_block_dirt_dc" || (sort == 29 && name.StartsWith( "wc/grime_" ));
				if ( key != null && (multiply || name == "wc/ch_lilypad" || IsGroundLayer( sort, name )) )
				{
					overlays.Remove( colorMaps.Count );
					terrain[colorMaps.Count] = (sort, multiply);
				}
				if ( key != null && sort == 1 )
				{
					baseColors[root] = key;
				}

				var flags = (SurfaceFlags)zone.ReadInt32( i - 96 );
				surfaces.Add( flags == SurfaceFlags.None ? ImpactSurfaces.FromName( name ) : ImpactSurfaces.GetSlot( flags ) );
				colorMaps.Add( key );
			}
			long origin = zone.MaterialOrigin( map );
			var batches = new Dictionary<int, List<int>>();
			for ( int i = 0; i < surfaceCount; i++ )
			{
				int surfaceOffset = map.SurfaceOffset + 32 * i;
				int first = zone.ReadInt32( surfaceOffset + 4 );
				int start = zone.ReadInt32( surfaceOffset + 12 );
				int count = zone.ReadUInt16( surfaceOffset + 10 ) * 3;
				int materialIndex = (int)((zone.ReadInt64( surfaceOffset + 16 ) - origin) / 16);
				if ( overlays.Contains( materialIndex ) || start < 0 || start > indexCount - count || first < 0 || first >= vertexCount )
				{
					continue;
				}

				if ( !batches.TryGetValue( materialIndex, out var batch ) )
				{
					batches[materialIndex] = batch = new();
				}

				for ( int j = 0; j < count; j += 3 )
				{
					int indexOffset = map.IndexOffset + 2 * (start + j);
					int a = first + zone.ReadUInt16( indexOffset );
					int b = first + zone.ReadUInt16( indexOffset + 2 );
					int d = first + zone.ReadUInt16( indexOffset + 4 );
					if ( a >= vertexCount || b >= vertexCount || d >= vertexCount || a == b || b == d || d == a )
					{
						continue;
					}

					batch.Add( a );
					batch.Add( d );
					batch.Add( b );
				}
			}
			foreach ( var (materialIndex, indices) in batches )
			{
				if ( indices.Count == 0 )
				{
					continue;
				}

				bool isLake = lake.Contains( materialIndex );
				bool isBanner = banners.Contains( materialIndex );
				bool isTerrain = terrain.TryGetValue( materialIndex, out var layer );
				var surface = owner.GetMaterial( materialIndex >= 0 && materialIndex < colorMaps.Count ? colorMaps[materialIndex] : null );
				if ( water.Contains( materialIndex ) )
				{
					surface = surface.CreateCopy( $"mw2_water_{catalog.Name}_{materialIndex}" );
					surface.SetFeature( "F_TRANSLUCENT", 1 );
					surface.Set( "g_flOpacityScale", 0.6f );
					surface.Set( "g_vColorTint", new Vector3( 0.32f, 0.35f, 0.28f ) );
				}
				else if ( tints.TryGetValue( materialIndex, out var tint ) )
				{
					surface = surface.CreateCopy( $"mw2_tint_{catalog.Name}_{materialIndex}" );
					surface.Set( "g_vColorTint", tint );
				}
				if ( isTerrain )
				{
					surface = CreateTerrainMaterial( surface, materialIndex, layer.Multiply );
				}

				var mesh = new Mesh( surface );
				var remap = new Dictionary<int, int>();
				var vertices = new List<Vertex>();
				var index = new List<int>( indices.Count );
				foreach ( int id in indices )
				{
					if ( !remap.TryGetValue( id, out var localIndex ) )
					{
						localIndex = vertices.Count;
						remap.Add( id, localIndex );
						int vertexOffset = map.VertexOffset + id * 44;
						var vertex = VertexAt( zone, vertexOffset, true );
						if ( isLake )
						{
							vertex.TexCoord0 = new Vector4( vertex.Position.x / 512f, vertex.Position.y / 512f, 0, 0 );
						}
						else if ( isBanner )
						{
							// The cloth lies on the wall plane. Offset only the
							// render vertices so the wall keeps its collision.
							vertex.Position += vertex.Normal * .25f;
						}
						else if ( isTerrain )
						{
							// Separate coplanar layers in IW4 sort order. Only the
							// base mesh contributes collision and impact surfaces.
							vertex.Position += vertex.Normal * (0.075f + 0.005f * (layer.Sort - 6));
							vertex.Color = new Color32( 255, 255, 255, zone.Data[vertexOffset + 19] );
						}
						vertices.Add( vertex );
					}
					index.Add( localIndex );
				}
				mesh.Bounds = BBox.FromPoints( vertices.Select( vertex => vertex.Position ) );
				mesh.CreateVertexBuffer( vertices.Count, vertices );
				mesh.CreateIndexBuffer( index.Count, index );
				builder.AddMesh( mesh );
				if ( !isTerrain && !ocean.Contains( materialIndex ) )
				{
					collision.AddRange( indices );
					byte id = materialIndex >= 0 && materialIndex < surfaces.Count ? surfaces[materialIndex] : (byte)0;
					for ( int j = 0; j < indices.Count; j += 3 )
					{
						faceMaterials.Add( id );
					}
				}
			}
			if ( collision.Count == 0 )
			{
				throw new InvalidDataException( catalog.Name );
			}

			builder.WithViewBounds( BBox.FromPoints( positions ) ).WithHullBounds( BBox.FromPoints( positions ) );
			builder.AddCollisionMesh( positions.AsSpan(), collision.ToArray().AsSpan(), faceMaterials.ToArray().AsSpan() );
			owner.Log.Info( $"{catalog.Name}: {collision.Count / 3} triangles, {colorMaps.Count( x => x != null )}/{materialCount} diffuse maps, {terrain.Count} blend layers" );
			return builder.Create();
		}
	}
}

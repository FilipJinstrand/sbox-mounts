namespace IW4;

public sealed partial class MW2Mount
{
	// Keep effect names for the geometry filters even when the image itself
	// cannot be decoded. Otherwise a solid material can replace a light beam.
	bool IsMaterialImage( string name ) => _imageNames.Contains( name )
		|| name is "floodlight_beam" or "water_stream_scrolling_dist" or "water_underpass_stream_dist";

	// Match material records to the color images in the installation. Packed
	// normal/specular maps stay available separately through images/.
	string ColorMap( Zone z, int p, int limit )
	{
		int stop = Math.Min( Math.Min( limit, p + 1600 ), z.Data.Length - 8 );
		for ( int i = p; i < stop; i++ )
		{
			if ( z.Data[i] != 255 || z.ReadInt64( i ) != -1 || z.Data[i + 8] < 33 || z.Data[i + 8] > 126 )
			{
				continue;
			}

			string name = z.ReadString( i + 8 ).TrimStart( ',' ).ToLowerInvariant();
			if ( name.StartsWith( "mc/" ) || name.StartsWith( "wc/" ) )
			{
				break;
			}

			if ( name.StartsWith( '~' ) || name.StartsWith( '$' ) || name.EndsWith( "_n" ) || name.EndsWith( "_nrml" ) || name.Contains( "_nml" ) ||
				name.EndsWith( "_s" ) || name.Contains( "_spc" ) || name.Contains( "_norm" ) || name.EndsWith( "_nor" ) || name.EndsWith( "bump" ) )
			{
				continue;
			}

			if ( IsMaterialImage( name ) )
			{
				return name;
			}
		}
		return null;
	}

	readonly Dictionary<string, Material> _materials = new();

	static readonly string[] CutoutNames =
	[
		"garden_flowers", "vehicle_hmmv_decal", "chainlink", "fence", "foliage", "grating", "shrub", "grasstuft", "leaf", "leaves",
		"reeds", "_grass_", "grass_col", "grassclump", "brush_", "palm", "vegitation", "vegetation", "hedge", "branch", "canopy",
		"tree_", "treeline", "tree0", "pine_", "ivy_col", "dandelion", "sugar_loaf", "rio_cristo", "rio_cliffside",
		"palmtrees", "potted_plant", "barbwire", "netting", "wiremesh", "grate", "newgrass", "zodiac_net", "_holes"
	];

	static Material BaseMaterial( string path )
	{
		var mat = Material.Create( path, "shaders/standard.shader" );
		mat.Set( "g_tNormal", Material.Load( "materials/default.vmat" ).GetTexture( "g_tNormal" ) );
		mat.Set( "g_tAmbientOcclusion", Texture.White );
		mat.Set( "g_tMetalness", Texture.Black );
		mat.Set( "g_tMetalnessReflectanceFresnel", Texture.Black );
		mat.Set( "g_tRoughness", Texture.White );
		string id = path.ToLowerInvariant();
		bool isGlass = id.Contains( "glass" ) && !id.Contains( "fiberglass" ) && !id.Contains( "grate" );
		bool isIce = id.Contains( "icicle_col" );
		bool isCutout = CutoutNames.Any( id.Contains );
		if ( isCutout || isGlass || isIce )
		{
			mat.SetFeature( "F_RENDER_BACKFACES", 1 );
		}

		if ( isCutout )
		{
			mat.SetFeature( "F_ALPHA_TEST", 1 );
			mat.Set( "g_flAlphaTestReference", 0.4f );
		}
		else if ( isGlass || isIce )
		{
			mat.SetFeature( "F_TRANSLUCENT", 1 );
			mat.Set( "g_flOpacityScale", isIce ? 0.78f : 0.38f );
		}
		return mat;
	}

	Material GetMaterial( string key )
	{
		key ??= "__plain";
		if ( _materials.TryGetValue( key, out var existing ) )
		{
			return existing;
		}

		var mat = BaseMaterial( "mw2_runtime_" + key );
		if ( key != "__plain" )
		{
			var t = Texture.Load( $"mount://mw2/images/{key}.iwi.vtex", true );
			if ( t != null && !t.IsError )
			{
				mat.Set( "g_tColor", t );
			}
		}
		else
		{
			mat.Set( "g_tColor", Texture.White );
			mat.Set( "g_vColorTint", new Vector3( 0.36f, 0.34f, 0.31f ) );
		}
		return _materials[key] = mat;
	}

	// Handles belong to a single zone. Only explicit images from matching model
	// layouts can be reused across maps. Conflicting images stay map-specific.
	sealed record ModelPalette( string Name, long[] Handles, List<string> Colors );
	readonly record struct ModelSlot( string Name, int Count, int Index );

	void ResolveSharedImages( IEnumerable<Dictionary<int, ModelPalette>> zones )
	{
		var images = new Dictionary<ModelSlot, string>();
		foreach ( var zone in zones )
		{
			foreach ( var model in zone.Values )
			{
				for ( int i = 0; i < model.Handles.Length; i++ )
				{
					if ( model.Handles[i] != -1 || model.Colors[i] == null )
					{
						continue;
					}

					var slot = new ModelSlot( model.Name, model.Handles.Length, i );
					Remember( images, slot, model.Colors[i] );
				}
			}
		}

		foreach ( var zone in zones )
		{
			var references = new Dictionary<long, string>();
			foreach ( var model in zone.Values )
			{
				for ( int i = 0; i < model.Handles.Length; i++ )
				{
					var slot = new ModelSlot( model.Name, model.Handles.Length, i );
					if ( !images.TryGetValue( slot, out var image ) )
					{
						image = ReferencedImage( slot );
					}

					if ( image == null || !IsMaterialImage( image ) )
					{
						continue;
					}

					if ( model.Handles[i] > 0 )
					{
						Remember( references, model.Handles[i], image );
					}
					else if ( model.Handles[i] == -1 )
					{
						model.Colors[i] ??= image;
					}
				}
			}

			foreach ( var model in zone.Values )
			{
				for ( int i = 0; i < model.Handles.Length; i++ )
				{
					if ( references.GetValueOrDefault( model.Handles[i] ) is string image )
					{
						model.Colors[i] = image;
					}
				}
			}
		}
	}

	// These slots are references in every map. Their images are named on
	// related models, such as the crane platform and the other flight signs.
	static string ReferencedImage( ModelSlot slot )
	{
		if ( slot.Name.StartsWith( "vehicle_80s_" ) && slot.Name.EndsWith( "dest" ) && slot.Index == 1 )
		{
			return "80s_destglass_col";
		}

		return slot switch
		{
			("machinery_crane02_scaffolding" or "machinery_crane02_cab", _, 0 ) => "machinery_crane02_beams_col",
			("machinery_crane02_cab", _, 1 ) => "machinery_crane02_cab_col",
			("machinery_scaffolding_railing01" or "machinery_scaffolding_end_railing01" or
				"machinery_scaffolding_end_railing_controls01", 2, 0 ) => "machinery_railing01_col",
			("me_plastic_crate2", 1, 0 ) => "plasticcrate_red",
			("cs_coffeemug01", 1, 0 ) => "coffee_vodka01_col",
			("sign_airport_departure_status_ontime", 2, 0 ) => "airport_departure_sign_arriving",
			_ => null
		};
	}

	static void Remember<T>( Dictionary<T, string> table, T key, string image )
	{
		if ( !table.TryAdd( key, image ) && table[key] != image )
		{
			table[key] = null;
		}
	}

	Dictionary<int, ModelPalette> IndexColors( Zone z, Zone.Catalog catalog )
	{
		var index = new Dictionary<int, ModelPalette>();
		var shared = new Dictionary<long, string>();
		var images = new Dictionary<long, string>();
		if ( catalog.Map != null )
		{
			// Models can reuse images introduced by world materials.
			_ = z.WorldMaterials( catalog.Map, images ).Count();
		}
		var aliases = new Dictionary<string, string>();
		List<string> previous = null;
		for ( int model = 0; model < catalog.Models.Count; model++ )
		{
			var prop = catalog.Models[model];
			if ( prop.SurfaceOffset == 0 )
			{
				previous = null;
				continue;
			}
			int limit = prop.SurfaceOffset > prop.At ? prop.SurfaceOffset
				: model + 1 < catalog.Models.Count ? catalog.Models[model + 1].At : z.Data.Length;
			int m = prop.At;
			int n = z.Data[m + 8];
			int roots = z.Data[m + 9];
			int start = prop.BoneStart;
			int slots = z.Data[m + 10];
			int table = z.ReadInt64( m + 40 ) == -1 ? start + 35 * n + 21 * (n - roots) : start;
			if ( slots == 0 || table + 8 * slots > limit || z.ReadInt64( m + 88 ) != -1 )
			{
				previous = null;
				continue;
			}

			var handles = Enumerable.Range( 0, slots ).Select( k => z.ReadInt64( table + k * 8 ) ).ToArray();
			// Adjacent variants can introduce a material table once and reuse
			// its first slots without repeating any handle in the original model.
			if ( previous != null && handles[0] > 0 && !shared.ContainsKey( handles[0] ) )
			{
				for ( int i = 0; i < Math.Min( previous.Count, slots ) && handles[i] == handles[0] + i * 8; i++ )
				{
					if ( previous[i] != null )
					{
						shared.TryAdd( handles[i], previous[i] );
					}
				}
			}
			previous = null;
			var origins = new Dictionary<long, int>();
			for ( int i = 0; i < slots; i++ )
			{
				if ( handles[i] > 0 && !shared.ContainsKey( handles[i] ) )
				{
					for ( int j = 0; j < i; j++ )
					{
						if ( handles[j] == -1 )
						{
							long candidate = handles[i] - 8 * j;
							origins[candidate] = origins.GetValueOrDefault( candidate ) + 1;
						}
					}
				}
			}
			long origin = origins.Count == 0 ? 0 : origins.MaxBy( x => x.Value ).Key;

			long address = origin > 0 ? origin - 1 + slots * 8 : 0;
			int inline = handles.Count( h => h == -1 );
			var palette = new List<string>();
			limit = Math.Min( limit, table + 200000 );
			for ( int j = table + slots * 8; j < limit - 8 && palette.Count < inline; j++ )
			{
				if ( z.Data[j] != 'm' || z.Data[j + 1] != 'c' || z.Data[j + 2] != '/' )
				{
					continue;
				}

				bool stub = z.Data[j - 1] == ',' && z.ReadInt64( j - 121 ) == -1;
				if ( z.ReadInt64( j - 120 ) != -1 && !stub )
				{
					continue;
				}

				string path = z.ReadString( j );
				if ( path.Length < 3 )
				{
					continue;
				}

				string name = path[3..];
				var key = stub ? null : z.ReadDiffuse( j, limit, images, ref address ).Image;
				if ( key == null )
				{
					key = aliases.GetValueOrDefault( name );
				}
				if ( !stub && (key == null || !IsMaterialImage( key )) )
				{
					key = ColorMap( z, j + path.Length + 1, limit );
				}
				if ( key == null )
				{
					var stem = name.StartsWith( "mtl_" ) ? name[4..] : name;
					key = new[] { stem + "_col", stem + "_c", stem, stem + "_color", stem.Replace( "brown", "brown_" ) + "_col" }.FirstOrDefault( _imageNames.Contains );
				}
				if ( key == null )
				{
					key = name switch
					{
						"mtl_arab_loadout_assault_metal" => "arab_assault_col",
						"mtl_machinery_crane02_cab_glass01" or "mtl_machinery_crane02_cab_glass02" => "glass_clear_col",
						"mtl_icbm_elevatorswitch_on" => "mtl_elevatorswitch",
						"mtl_cafe_coffee_machine02" => "coffee_machine01_col",
						"mtl_80s_econdestroy_green_cloth" or "mtl_80s_econdestroy_green_metal" or
							"mtl_80s_econdestroy_green_rubber" => "80s_econdestroy_green_col",
						"ice_icicle" => "icicle_col",
						"mtl_emergencylightopaque" => "emergency_light01_col",
						"mtl_emergencylightopaque_brightblue" => "emergency_light01_brightblue_col",
						"mtl_emergencylightopaque_blue" => "emergency_light01_blue_col",
						"mtl_air_mask_opaque" => "air_mask_col",
						"mtl_sign_shakar" => "me_sign_shakar",
						"mtl_stage_lights01_on" => "ch_stage_light01_col",
						"mtl_cafe_light_on" => "cafe_light_col",
						"mtl_coffeemug_vodkabottle" or "mtl_coffeemug_vodkabottle_inside" => "coffee_vodka01_col",
						"mtl_pine" => "tree_pine_col",
						"mtl_hanging_clothes" => "xpec_hanging_clothes_col",
						"ch_wall_floor_destroyed" => "ch_floor_broken02_col",
						"com_glass_clear" => "glass_clear_col",
						"mtl_palmtree_bark" => "palmtrees_col",
						"mtl_zodiac_inside" or "mtl_zodiac_outside" => "zodiac_col",
						_ => null
					};
				}

				if ( key != null && IsMaterialImage( key ) )
				{
					aliases[name] = key;
				}
				else
				{
					key = null;
				}
				palette.Add( key );
			}
			if ( inline != palette.Count )
			{
				index[m] = new( prop.Name, Array.Empty<long>(), palette );
				continue;
			}

			previous = handles.All( h => h == -1 ) ? palette : null;

			int fresh = 0;
			var colors = new List<string>();
			foreach ( long handle in handles )
			{
				string key = handle == -1 ? palette[fresh++] : shared.GetValueOrDefault( handle );
				if ( handle == -1 && origin > 0 && key != null )
				{
					shared.TryAdd( origin + 8 * colors.Count, key );
				}

				colors.Add( key );
			}
			index[m] = new( prop.Name, handles, colors );
		}
		return index;
	}
}

namespace IW4;

public sealed partial class MW2Mount
{
	// A complete weapon, its XModel and its XAnims can have three different
	// names. Surface numbers select the unmodified gun and raised iron sights.
	sealed record Weapon( string Id, string Model, string Prefix, int[] Slots,
		string WorldSurface, int[] WorldSlots, string Title, string Icon, string Shot )
	{
		public string Name => Id + "_mp";

		// IW4's tag_weapon sits forward of the grip. Sandbox attaches
		// hold_R at the palm. Keep this adjustment off the pickup mesh.
		public Vector3 GripOffset => Id switch
		{
			"p90" => new( 12.8f, 0, 2 ),
			"fn2000" => new( 13, 0, 2 ),
			"kriss" or "ump45" => new( 10.5f, 0, 0 ),
			_ => new( 10.5f, 0, 1.6f )
		};

		public string Animation( string clip )
		{
			string suffix = (Id, clip) switch
			{
				("usp", "pullout" ) => "pullout1",
				("scar", "reload_empty" ) => "reload_empty_alt",
				("m16" or "ump45" or "fal" or "beretta" or "usp" or "aa12", "ads_fire" ) => "fire_ads",
				_ => clip
			};
			return $"viewmodel_{Prefix}_{suffix}";
		}
	}

	static readonly Weapon[] Weapons =
	[
		new( "ak47", "ak47_tactical", "ak47_tac", [0, 1, 2, 3, 4, 6, 7],
			"ak_tactical", [0, 1, 2],
			"AK-47", "ak47", "ak47/weap_ak47_slst_3" ),
		new( "m4", "m4", "m4", [0, 1, 2, 30],
			"m4", [0, 1],
			"M4A1", "m4carbine", "m4/weap_m4_slst_1c4" ),
		new( "m16", "m16", "m16", [0, 1, 2, 3, 4],
			"m16", [0, 1, 2],
			"M16A4", "m16a4", "m4/weap_m4_slst_65dmp" ),
		new( "scar", "scar_h", "scar_h", [0, 1, 2, 3, 5],
			"scar_h", [0, 1, 3],
			"SCAR-H", "scar_h", "scar/weap_scar_slst_06b4" ),
		new( "masada", "magpul_masada_dust", "masadahb_open", [0, 1, 2, 3, 5, 6],
			"magpul_masada", [0, 1, 2, 3, 5],
			"ACR", "masada", "magpul/weap_magpul_slst_4b" ),
		new( "famas", "famas", "famas", [1, 2, 3],
			"famas_f1", [1, 2, 3],
			"FAMAS", "famas", "famas/weap_famas_slst_1" ),
		new( "fal", "fn_fal", "fal", [0, 1, 2, 3],
			"fn_fal", [0, 1],
			"FAL", "fnfal", "fnfal/weap_fnfal_slst_01c" ),
		new( "fn2000", "f2000", "fn2000", [0, 3, 4, 6],
			"fn2000", [0, 1, 2, 4],
			"F2000", "fn2000", "fn2000/weap_fn2000_slst_11" ),
		new( "mp5k", "mp5k", "mp5_grip", [0, 1, 2, 3, 21],
			"mp5k", [0, 1, 2],
			"MP5K", "mp5k", "mp5/weap_mp5_slst_6m3" ),
		new( "ump45", "ump45", "ump45", [0, 1, 2],
			"ump45", [0, 1, 2],
			"UMP45", "ump45", "ump45/weap_ump45_slst_10b" ),
		new( "p90", "p90", "p90", [0, 1, 2, 3, 4, 5, 6, 7],
			"p90", [0, 1],
			"P90", "p90", "p90/weap_p90_slst_1" ),
		new( "kriss", "kriss_super_v", "kriss", [0, 1, 2, 4, 7],
			"kriss_vector", [0, 1, 4],
			"Vector", "kriss", "kriss/wpnfire_kriss_v2_03" ),
		new( "pp2000", "p2000", "pp2000", [0, 1, 2, 3, 4, 5, 6, 7],
			"pp2000", [0, 1],
			"PP2000", "pp2000", "pp2000/weap_pp2000_slst_01c2" ),
		new( "glock", "glock", "glock", [0, 1, 2],
			"glock", [0, 1],
			"G18", "glock", "glock/weap_glock_slst_1d2" ),
		new( "beretta", "beretta", "beretta_tactical", [0, 1, 2, 3, 4, 5],
			"beretta", [0],
			"M9", "m9beretta", "beretta/weap_beretta_slst_3c" ),
		new( "usp", "usp", "usp", [0, 1, 2, 3],
			"usp", [1, 2],
			"USP.45", "usp_45", "colt45/weap_usp45_slst_y1b" ),
		new( "deserteagle", "desert_eagle_tactical", "desert_eagle_tac", [0, 1, 2, 3, 4],
			"desert_eagle_tactical", [0],
			"Desert Eagle", "desert_eagle", "de/weap_deserteagle_slst_2" ),
		new( "aa12", "aa12", "aa12", [0, 1, 2],
			"aa12", [0, 1, 2],
			"AA-12", "aa12", "shotgun/weap_aa12_slst_1" )
	];

	// Locate base definitions once. Substrings such as gl_m4_mp are also
	// present in the zone and must not be mistaken for m4_mp.
	static Dictionary<string, int> WeaponDefinitions( Zone zone )
	{
		var offsets = new Dictionary<string, int>();
		var data = zone.Data.AsSpan();
		int cursor = 160;
		while ( cursor < data.Length )
		{
			int match = data[cursor..].IndexOf( "_mp\0"u8 );
			if ( match < 0 )
			{
				break;
			}

			int start = cursor + match;
			cursor = start + 4;
			while ( start > 160 && char.IsAsciiLetterOrDigit( (char)data[start - 1] ) )
			{
				start--;
			}

			int header = start - 160;
			if ( cursor > data.Length - 1680 || zone.ReadInt64( header ) != -1 || zone.ReadInt64( header + 8 ) != -1 ||
				zone.ReadInt32( header + 52 ) is < 1 or > 200 || zone.ReadInt32( header + 60 ) is < 30 or > 1000 ||
				!(zone.ReadFloat( header + 72 ) > 0) || !(zone.ReadFloat( header + 76 ) > 0) )
			{
				continue;
			}

			offsets[zone.ReadString( start )] = start;
		}
		return offsets;
	}

	void RegisterWeapons( MountContext context, Zone.Catalog catalog, Dictionary<int, ModelPalette> palettes,
		Dictionary<string, int> definitions )
	{
		var arms = catalog.Models.FirstOrDefault( p => p.Name == "viewmodel_base_viewhands" && p.SurfaceOffset != 0 );
		if ( arms == null )
		{
			return;
		}

		// Some world models share their name with an earlier asset. The LOD
		// surface name is inline even when the XModel name is a reference.
		var zone = GetZone( catalog.Name );
		var worldModels = catalog.Models
			.Where( model => model.SurfaceOffset != 0 && zone.ReadInt64( model.At + 40 ) == -1 )
			.ToLookup( model => zone.ReadString( model.SurfaceOffset + 48 ) );

		foreach ( var weapon in Weapons )
		{
			string surface = $"weapon_{weapon.WorldSurface}_lod01";
			var world = worldModels[surface + "0"].FirstOrDefault() ?? worldModels[surface + "1"].FirstOrDefault();
			var gun = catalog.Models.FirstOrDefault( p => p.Name == "viewmodel_" + weapon.Model && p.SurfaceOffset != 0 );
			if ( world == null || !palettes.TryGetValue( world.At, out var worldPalette ) ||
				gun == null || !definitions.TryGetValue( weapon.Name, out int offset ) ||
				!palettes.TryGetValue( gun.At, out var palette ) )
			{
				continue;
			}

			var clips = new Dictionary<string, Zone.Motion>();
			foreach ( var sequence in FirstPerson.Sequences )
			{
				var name = weapon.Animation( sequence );
				var animation = catalog.Anims.FirstOrDefault( a => a.Name == name );
				if ( animation != null )
				{
					clips.Add( sequence, animation );
				}
			}

			if ( clips.Count != FirstPerson.Sequences.Length )
			{
				continue;
			}

			var rig = new FirstPerson( this, catalog, arms, gun, weapon, offset, palette.Colors, clips );
			context.Add( ResourceType.Model, $"viewmodels/{weapon.Name}", rig );
			var pickup = new PropLoader( this, catalog, world, worldPalette.Colors, weapon ) { Flags = ResourceFlags.DeveloperOnly };
			context.Add( ResourceType.Model, $"weapons/{weapon.Name}", pickup );

			var prefab = new WeaponPrefab( weapon, rig );
			prefab.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, $"entities/weapons/{weapon.Id}.prefab", prefab );
		}
	}
}

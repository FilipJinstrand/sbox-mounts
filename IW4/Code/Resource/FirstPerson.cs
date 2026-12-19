namespace IW4;

public sealed partial class MW2Mount
{
	// IW4 binds the first-person weapon to tag_weapon on the arm model.
	// Keep only the base weapon slots. Optics, launchers and other attachments
	// are separate optional surfaces in the same XModel.
	sealed class FirstPerson( MW2Mount owner, Zone.Catalog catalog, Zone.Prop arms, Zone.Prop gun,
		Weapon weapon, int definition, List<string> colors, Dictionary<string, Zone.Motion> clips ) : ResourceLoader<MW2Mount>,
		IEnumerable<(Material, Vertex[], int[], Color32[], Color32[])>, IEnumerable<(string, Vector4)>,
		IEnumerable<(string, string, float)>
	{
		internal static readonly string[] Sequences = { "idle", "fire", "reload", "reload_empty", "pullout", "ads_up", "ads_down", "ads_fire", "sprint_in", "sprint_loop", "sprint_out" };

		// XAnim notify records follow the bone names. The timestamp is a
		// fraction of the clip, so it remains valid at any playback rate.
		IEnumerator<(string, string, float)> IEnumerable<(string, string, float)>.GetEnumerator()
		{
			var z = owner.GetZone( catalog.Name );
			foreach ( var (sequence, motion) in clips )
			{
				int header = motion.At;
				int start = header + 137 + motion.Name.Length + 2 * z.Data[header + 30];
				int count = z.Data[header + 31];
				for ( int i = 0; i < count; i++ )
				{
					int record = start + 8 * i;
					string name = z.Bone( z.ReadUInt16( record ) );
					float time = z.ReadFloat( record + 4 );
					if ( time is >= 0 and <= 1 && name.StartsWith( "weap_" ) )
					{
						yield return (sequence, name, time);
					}
				}
			}
		}

		// IW4 v276 stores the 160-byte complete definition immediately
		// before the weapon name, followed by the inline WeaponDef.
		IEnumerator<(string, Vector4)> IEnumerable<(string, Vector4)>.GetEnumerator()
		{
			var z = owner.GetZone( catalog.Name );
			int h = Header;
			int d = WeaponData;
			yield return ("magazine", new Vector4( z.ReadInt32( h + 52 ), 0, 0, 0 ));

			Vector4 Kick( int k ) => new( z.ReadFloat( k ), z.ReadFloat( k + 4 ), z.ReadFloat( k + 8 ), z.ReadFloat( k + 12 ) );
			yield return ("hip", Kick( d + 1664 ));
			yield return ("ads", Kick( d + 1596 ));
			yield return ("hipGun", Kick( d + 1632 ));
			yield return ("adsGun", Kick( d + 1564 ));
			yield return ("spread", new Vector4( z.ReadFloat( d + 1168 ), z.ReadFloat( d + 1180 ), z.ReadFloat( d + 1192 ), z.ReadFloat( d + 1196 ) ));
			yield return ("motion", new Vector4( z.ReadFloat( d + 1204 ), z.ReadFloat( d + 1620 ), 0, 0 ));
			// IW4 WeaponDef pose offsets and rates, followed by idle and sway.
			Vector4 Pose( int k ) => new( Vec( z, d + k ), 0 );
			yield return ("standMove", Pose( 576 ));
			yield return ("standRot", Pose( 588 ));
			yield return ("strafeMove", Pose( 600 ));
			yield return ("strafeRot", Pose( 612 ));
			yield return ("duckOffset", Pose( 624 ));
			yield return ("duckMove", Pose( 636 ));
			yield return ("duckRot", Pose( 648 ));
			yield return ("rates", new Vector4( z.ReadFloat( d + 696 ), z.ReadFloat( d + 716 ), z.ReadFloat( d + 1160 ), z.ReadFloat( d + 1164 ) ));
			yield return ("sprintTimes", new Vector4( z.ReadInt32( d + 1008 ), z.ReadInt32( d + 1012 ), z.ReadInt32( d + 1016 ), 0 ) * .001f);
			yield return ("idle", Kick( d + 1220 ));
			yield return ("idleFactors", Kick( d + 1236 ));
			yield return ("sway", Kick( d + 1252 ));
			yield return ("adsSway", Kick( d + 1280 ));
			yield return ("swayOffset", new Vector4( z.ReadFloat( d + 1268 ), z.ReadFloat( d + 1272 ), z.ReadFloat( d + 1296 ), z.ReadFloat( d + 1300 ) ));
			yield return ("timing", new Vector4( z.ReadFloat( h + 76 ), z.ReadFloat( h + 72 ), z.ReadInt32( h + 60 ) * .001f, z.ReadInt32( h + 44 ) * .001f ));
		}

		readonly List<(Material, Vertex[], int[], Color32[], Color32[])> _partsData = new();
		public IEnumerator<(Material, Vertex[], int[], Color32[], Color32[])> GetEnumerator() => _partsData.GetEnumerator();
		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

		protected override void Shutdown()
		{
			_partsData.Clear();
		}

		int Header => definition - 160;
		int WeaponData => definition + weapon.Name.Length + 1;

		internal int MaxReserve => Math.Clamp( owner.GetZone( catalog.Name ).ReadInt32( WeaponData + 860 ), 1, 2000 );

		internal void Configure( IW4Weapon gun )
		{
			var zone = owner.GetZone( catalog.Name );
			int h = Header;
			int d = WeaponData;
			int Field( int offset ) => zone.ReadInt32( d + offset );
			float Value( int offset ) => zone.ReadFloat( d + offset );
			float Seconds( int offset ) => Math.Clamp( zone.ReadInt32( offset ), 30, 10000 ) * .001f;

			gun.ClipMaxSize = zone.ReadInt32( h + 52 );
			gun.StartingAmmo = Math.Clamp( Field( 824 ) - gun.ClipMaxSize, 0, MaxReserve );
			gun.PrimaryDelay = Seconds( h + 60 );
			gun.AimInTime = Seconds( h + 44 );
			gun.AimOutTime = Seconds( h + 48 );
			gun.AimFovScale = Math.Clamp( zone.ReadFloat( h + 40 ) / 65f, .4f, 1 );
			gun.DeployTime = Duration( "pullout" );
			gun.ReloadTime = gun.TacticalTime = Seconds( d + 948 );
			gun.EmptyTime = Seconds( d + 956 );

			// Hip spread has separate standing and crouching limits. Shotguns
			// keep their pellet cone even when the sights are fully raised.
			float minimum = Value( 1168 );
			float maximum = Value( 1180 );
			gun.CrouchSpread = new Vector2( Value( 1172 ), Value( 1184 ) );
			gun.AimSpread = Value( 1620 );
			gun.Ballistics = new()
			{
				Damage = Math.Clamp( Field( 888 ), 1, 500 ),
				Pellets = Math.Clamp( Field( 864 ), 1, 32 ),
				SpreadBase = new Vector2( minimum ),
				SpreadGrowth = new Vector2( maximum - minimum ),
				SpreadRecovery = 1 / MathF.Max( 1, Value( 1192 ) ),
				Range = gun.AimSpread > 0 ? 1800 : 9000
			};

			Vector4 Kick( int offset ) => new( Value( offset ), Value( offset + 4 ), Value( offset + 8 ), Value( offset + 12 ) );
			gun.HipKick = Kick( 1664 );
			gun.AimKick = Kick( 1596 );
			gun.StrafeTilt = Value( 620 );
			gun.CrouchOffset = Vec( zone, d + 624 );
		}

		internal float Duration( string clip )
		{
			var zone = owner.GetZone( catalog.Name );
			int header = clips[clip].At;
			float rate = zone.ReadFloat( header + 44 );
			return rate > 0 ? zone.ReadUInt16( header + 18 ) / rate : 0;
		}

		string GunColor( int slot )
		{
			// Several material slots share image references with attachments.
			// The body and magazine use the same color atlas on these models.
			return (weapon.Id, slot) switch
			{
				("ak47", 6 ) => "weapon_ris_mount_a_col",
				("ak47", 7 ) => "weapon_trinium_site_white",
				("ak47", _ ) => "weapon_ak_tactical_col",
				("famas", 2 or 3 ) => "weapon_famas_f1_col",
				("fn2000", 4 or 6 ) => "weapon_fn2000_new_col",
				_ => colors.ElementAtOrDefault( slot ) ?? colors.FirstOrDefault()
			};
		}

		void SavePart( string color, Skin[] vertices, int[] triangles )
		{
			_partsData.Add( (owner.GetMaterial( owner._imageNames.Contains( color ) ? color : null ),
				vertices.Select( s => new Vertex { Position = s.Position, Normal = s.Normal, Tangent = s.Tangent, TexCoord0 = new Vector4( s.UV.x, s.UV.y, 0, 0 ), Color = s.Color } ).ToArray(),
				triangles, vertices.Select( s => s.Indices ).ToArray(), vertices.Select( s => s.Blend ).ToArray()) );
		}

		static Transform ReadBind( Zone zone, Zone.Prop model, int joint )
		{
			int count = zone.Data[model.At + 8];
			int matrices = model.BoneStart + 3 * count + 21 * (count - 1);
			int p = matrices + joint * 32;
			var rotation = new Rotation( zone.ReadFloat( p ), zone.ReadFloat( p + 4 ), zone.ReadFloat( p + 8 ), zone.ReadFloat( p + 12 ) ).Normal;
			return new Transform( Vec( zone, p + 16 ), rotation );
		}

		// Held models are rigid. Use the same tags as the animated view model,
		// expressed in the gun's own bind space.
		internal static void AddGunAttachments( ModelBuilder builder, Zone zone, Zone.Prop model )
		{
			for ( int i = 0; i < zone.Data[model.At + 8]; i++ )
			{
				string tag = zone.Bone( zone.ReadUInt16( model.BoneStart + i * 2 ) );
				if ( tag is "tag_flash" or "tag_brass" )
				{
					var bind = ReadBind( zone, model, i );
					builder.AddAttachment( tag[4..], bind.Position, bind.Rotation, null );
				}
			}
		}

		protected override object Load()
		{
			_partsData.Clear();
			var z = owner.GetZone( catalog.Name );
			var builder = Model.Builder.WithName( Path );
			var names = new List<string>();
			var rest = new List<Transform>();
			var world = new List<Transform>();
			int AddRig( Zone.Prop prop, int attach )
			{
				int offset = names.Count;
				int m = prop.At;
				int n = z.Data[m + 8];
				int start = prop.BoneStart;
				if ( n == 0 || offset + n > 256 || z.Data[m + 9] != 1 )
				{
					throw new InvalidDataException( "Unsupported viewmodel skeleton" );
				}
				int pa = start + 2 * n;
				for ( int j = 0; j < n; j++ )
				{
					int par = j == 0 ? attach : offset + j - z.Data[pa + j - 1];
					if ( par >= world.Count || par < -1 )
					{
						throw new InvalidDataException( "Invalid rig parent" );
					}

					var transform = ReadBind( z, prop, j );
					if ( attach >= 0 )
					{
						transform = world[attach].ToWorld( transform );
					}

					string bone = z.Bone( z.ReadUInt16( start + j * 2 ) );
					var local = par < 0 ? transform : world[par].ToLocal( transform );
					names.Add( bone );
					rest.Add( local );
					world.Add( transform );
					// The model needs the absolute bind pose. Animation frames stay parent-relative.
					builder.AddBone( bone, transform.Position, transform.Rotation, par < 0 ? null : names[par] );
					if ( attach >= 0 && bone is ("tag_flash" or "tag_brass") )
					{
						builder.AddAttachment( bone[4..], Vector3.Zero, Rotation.Identity, bone );
					}
				}
				return offset;
			}
			AddRig( arms, -1 );
			int mount = names.IndexOf( "tag_weapon" );
			if ( mount < 0 )
			{
				throw new InvalidDataException( "Viewhands have no weapon attachment" );
			}

			int gunOffset = AddRig( gun, mount );
			void Geometry( Zone.Prop prop, int offset )
			{
				var parts = z.Parts( prop.SurfaceOffset );
				foreach ( var part in parts )
				{
					int h = part.Header, vc = z.ReadUInt16( h + 2 ), tc = z.ReadUInt16( h + 4 );
					int slot = (h - prop.SurfaceOffset - 49 - z.ReadString( prop.SurfaceOffset + 48 ).Length) / 88;
					if ( offset > 0 && !weapon.Slots.Contains( slot ) )
					{
						continue;
					}

					string color = offset == 0 ? slot switch
					{
						0 => "us_army_glove_col",
						4 => "us_army_alpha_col",
						_ => "us_army_sleeve_gps_col"
					} : GunColor( slot );
					var mesh = new Mesh( owner.GetMaterial( owner._imageNames.Contains( color ) ? color : null ) );
					var skin = new Skin[vc];
					for ( int i = 0; i < vc; i++ )
					{
						var v = VertexAt( z, part.Vertex + i * 32, false );
						if ( offset > 0 )
						{
							v.Position = world[mount].PointToWorld( v.Position );
							v.Normal = world[mount].Rotation * v.Normal;
							v.Tangent = new Vector4( world[mount].Rotation * new Vector3( v.Tangent.x, v.Tangent.y, v.Tangent.z ), v.Tangent.w );
						}
						skin[i] = new Skin { V = v, Joints = (uint)offset, Weights = new Vector4( 1, 0, 0, 0 ) };
					}
					ReadSkinWeights( z, part, skin, offset, z.Data[prop.At + 8] );
					var indices = new int[tc * 3];
					for ( int j = 0; j < tc; j++ )
					{
						int p = part.Index + j * 6;
						indices[j * 3] = z.ReadUInt16( p );
						indices[j * 3 + 1] = z.ReadUInt16( p + 4 );
						indices[j * 3 + 2] = z.ReadUInt16( p + 2 );
					}
					if ( indices.Any( x => x >= vc ) )
					{
						continue;
					}

					SavePart( color, skin, indices );
					mesh.Bounds = BBox.FromPositionAndSize( Vector3.Up * 50, 160 );
					mesh.CreateVertexBuffer( vc, skin.AsSpan() );
					mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
					builder.AddMesh( mesh );
					if ( offset > 0 && (weapon.Id, slot) is ("ak47", 4 ) or ("fal", 1 ) )
					{
						// The spare magazine shares both buffers with the primary.
						int clip = names.IndexOf( "tag_clip" );
						if ( clip < offset )
						{
							throw new InvalidDataException( "Missing magazine attachment" );
						}

						for ( int i = 0; i < skin.Length; i++ )
						{
							skin[i].Joints = (uint)clip;
						}

						var copy = new Mesh( owner.GetMaterial( color ) ) { Bounds = BBox.FromPositionAndSize( Vector3.Up * 50, 160 ) };
						copy.CreateVertexBuffer( vc, skin.AsSpan() );
						copy.CreateIndexBuffer( indices.Length, indices.AsSpan() );
						SavePart( color, skin, indices );
						builder.AddMesh( copy );
					}
				}
			}
			Geometry( arms, 0 );
			Geometry( gun, gunOffset );
			var idle = z.Decode( clips["idle"] );
			var defaults = rest.ToArray();
			int boltIndex = Array.IndexOf( idle.Names, "j_bolt2" );
			var boltIdle = boltIndex >= 0 ? Key( idle, boltIndex ).Position : Vector3.Zero;
			var raised = z.Decode( clips["ads_up"] );
			int ads = Array.IndexOf( raised.Names, "tag_ads" );
			var sight = ads < 0 ? Transform.Zero : Key( raised, (raised.Frames - 1) * raised.Names.Length + ads );
			foreach ( string clip in Sequences )
			{
				var a = clips[clip];
				var pose = clip == "idle" ? idle : z.Decode( a );
				var anim = builder.AddAnimation( clip, pose.Rate ).WithLooping( clip is "idle" or "sprint_loop" );
				int[] tracks = names.Select( n => Array.IndexOf( pose.Names, n ) ).ToArray();
				var frame = new Transform[names.Count];
				for ( int f = 0; f < pose.Frames; f++ )
				{
					for ( int i = 0; i < frame.Length; i++ )
					{
						var value = tracks[i] < 0 ? defaults[i] : Key( pose, f * pose.Names.Length + tracks[i] );
						// The magazine's translation keys are displacements from
						// its seated pivot, including the small nonzero keys near rest.
						if ( tracks[i] >= 0 && names[i] is ("tag_clip" or "tag_clip_02") && clip is ("reload" or "reload_empty") )
						{
							value.Position += rest[i].Position;
						}
						else if ( tracks[i] >= 0 && value.Position.LengthSquared < 0.0000001f )
						{
							value.Position = rest[i].Position;
						}

						if ( tracks[i] >= 0 && boltIndex >= 0 && names[i] == "j_bolt2" )
						{
							value.Position = rest[i].Position + (value.Position - boltIdle);
						}

						if ( ads >= 0 && clip == "ads_fire" && names[i] == "tag_ads" )
						{
							value = sight;
						}

						frame[i] = value;
					}
					if ( clip == "idle" && f == 0 )
					{
						frame.CopyTo( defaults, 0 );
					}

					anim.AddFrame( frame.AsSpan() );
					// A static pose still needs an interval for s&box to loop it.
					if ( pose.Frames == 1 )
					{
						anim.AddFrame( frame.AsSpan() );
					}
				}
			}
			return builder.WithViewBounds( BBox.FromPositionAndSize( Vector3.Up * 50, 160 ) ).Create();
		}
	}
}

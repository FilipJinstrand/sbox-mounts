namespace IW4;

public sealed partial class MW2Mount
{
	sealed class PropLoader( MW2Mount owner, Zone.Catalog catalog, Zone.Prop prop, List<string> colors, Weapon pickup = null ) : ResourceLoader<MW2Mount>,
		IEnumerable<(Material, Vertex[], int[], Color32[], Color32[])>
	{
		// Only retain CPU skin data for animated characters and their held weapon.
		readonly List<(Material, Vertex[], int[], Color32[], Color32[])> _parts = new();
		public IEnumerator<(Material, Vertex[], int[], Color32[], Color32[])> GetEnumerator() => _parts.GetEnumerator();
		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

		protected override void Shutdown()
		{
			_parts.Clear();
		}

		protected override object Load()
		{
			_parts.Clear();
			var zone = owner.GetZone( catalog.Name );
			var builder = Model.Builder.WithName( Path );
			if ( pickup != null )
			{
				FirstPerson.AddGunAttachments( builder, zone, prop );
			}

			int modelOffset = prop.At;
			int boneCount = zone.Data[modelOffset + 8];
			int rootCount = zone.Data[modelOffset + 9];
			int start = prop.BoneStart;
			bool hasSkeleton = pickup == null && boneCount > 1 && boneCount < 200
				&& zone.ReadInt64( modelOffset + 40 ) == -1
				&& zone.ReadInt64( modelOffset + 48 ) == -1
				&& zone.ReadInt64( modelOffset + 56 ) == -1
				&& zone.ReadInt64( modelOffset + 64 ) == -1;
			var bones = new string[boneCount];
			var bind = new Transform[boneCount];
			var absolute = new Transform[boneCount];
			if ( hasSkeleton )
			{
				int parentsOffset = start + boneCount * 2;
				int rotationOffset = parentsOffset + boneCount - rootCount;
				int translationOffset = rotationOffset + 8 * (boneCount - rootCount);
				var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
				for ( int i = 0; i < boneCount; i++ )
				{
					int j = i - rootCount;
					int parent = j < 0 ? -1 : i - zone.Data[parentsOffset + j];
					string name = zone.Bone( zone.ReadUInt16( start + 2 * i ) );
					bones[i] = seen.Add( name ) ? name : name + "_" + i;
					float Val( int k ) => (short)zone.ReadUInt16( rotationOffset + 8 * j + 2 * k ) / 32767f;
					var rot = j < 0 ? Rotation.Identity : new Rotation( Val( 0 ), Val( 1 ), Val( 2 ), Val( 3 ) ).Normal;
					var pos = j < 0 ? Vector3.Zero : Vec( zone, translationOffset + 12 * j );
					if ( !float.IsFinite( pos.Length ) || pos.Length > 50000 )
					{
						throw new InvalidDataException( prop.Name );
					}

					bind[i] = new Transform( pos, rot );
					bool hasParent = parent >= 0 && parent < i;
					absolute[i] = hasParent ? absolute[parent].ToWorld( bind[i] ) : bind[i];
					builder.AddBone( bones[i], absolute[i].Position, absolute[i].Rotation, hasParent ? bones[parent] : null );
				}
			}
			var points = new List<Vector3>();
			var triangles = new List<int>();
			var faceMaterials = new List<byte>();
			// Placed props such as the tanker have bones but are static in the map.
			bool character = prop.Name.StartsWith( "mp_body_" ) || prop.Name.StartsWith( "head_" );
			bool needsCollision = !hasSkeleton || catalog.Map != null && !character;
			if ( needsCollision )
			{
				AddImpactSurfaces( builder );
			}

			var parts = zone.Parts( prop.SurfaceOffset );
			int firstHeader = prop.SurfaceOffset + 49 + zone.ReadString( prop.SurfaceOffset + 48 ).Length;
			int Slot( Zone.Part part ) => (part.Header - firstHeader) / 88;
			bool jeep = prop.Name == "vehicle_uaz_open_destructible";
			bool hasWindshield = jeep && parts.Any( part => Slot( part ) == 17 );
			foreach ( var part in parts )
			{
				int header = part.Header;
				int vertexCount = zone.ReadUInt16( header + 2 );
				int triangleCount = zone.ReadUInt16( header + 4 );
				int slot = Slot( part );
				// World and view models have different attachment and sight slots.
				if ( pickup != null && !pickup.WorldSlots.Contains( slot ) )
				{
					continue;
				}

				// Keep the UAZ intact. Hide damaged lights and the blood
				// overlay. Where the intact pane is a missing shared mesh,
				// reuse the alternate pane with the clean glass material.
				if ( jeep && (slot is 0 or 1 or 28 || slot == 2 && hasWindshield) )
				{
					continue;
				}

				string key = pickup?.Id switch
				{
					_ when jeep && slot == 2 => "vehicle_uaz_glass_col",
					"famas" => "weapon_famas_f1_col",
					"fn2000" when slot != 2 => "weapon_fn2000_new_col",
					"fn2000" => "weapon_fn2000_iron_new_col",
					_ => colors.ElementAtOrDefault( slot ) ?? colors.FirstOrDefault()
				};
				// Lit fixtures include separate additive halos and beam cards.
				// Keep the housing and bulb, including their collision.
				if ( key is "floodlight_beam" or "spotlight_lensflare" or "flare_a" )
				{
					continue;
				}

				// Static vehicles display their intact panes and lamps. Both
				// damage states often share exactly the same geometry.
				if ( prop.Name.StartsWith( "vehicle_" ) && prop.Name.Contains( "_destructible" )
					&& key is "shattered_glass_col" or "glass_shattered_col" or "vehicle_uaz_dsr_col" )
				{
					continue;
				}

				// These white masks were only used in the original shadow pass.
				if ( key is "tree_shadowcaster" or "shadowcaster" or "shadow" || key?.StartsWith( "shadow_caster" ) == true )
				{
					continue;
				}

				if ( key == null && prop.Name == "afch_flatrock_01" )
				{
					key = "rock_brown_2_col";
				}

				if ( key == null && prop.Name == "com_barrel_biohazard_dirt" && slot == 1 )
				{
					continue;
				}

				if ( key == null && prop.Name.StartsWith( "viewmodel_ak47" ) )
				{
					key = "weapon_ak47_c";
				}

				if ( key == null && prop.Name.Contains( "shrub" ) )
				{
					key = "desertshrubs";
				}

				var material = owner.GetMaterial( key );
				var mesh = new Mesh( material );
				var vertices = new Vertex[vertexCount];
				int offset = points.Count;
				for ( int i = 0; i < vertexCount; i++ )
				{
					vertices[i] = VertexAt( zone, part.Vertex + i * 32, false );
					if ( !float.IsFinite( vertices[i].Position.Length ) )
					{
						throw new InvalidDataException( prop.Name );
					}

					points.Add( vertices[i].Position );
				}
				var indices = new List<int>( triangleCount * 3 );
				var materialId = ImpactSurfaces.FromName( key + " " + prop.Name );
				for ( int j = 0; j < triangleCount; j++ )
				{
					int p = part.Index + j * 6;
					int a = zone.ReadUInt16( p );
					int b = zone.ReadUInt16( p + 2 );
					int d = zone.ReadUInt16( p + 4 );
					if ( a >= vertexCount || b >= vertexCount || d >= vertexCount )
					{
						continue;
					}

					indices.Add( a );
					indices.Add( d );
					indices.Add( b );
					triangles.Add( a + offset );
					triangles.Add( d + offset );
					triangles.Add( b + offset );
					if ( needsCollision )
					{
						faceMaterials.Add( materialId );
					}
				}
				if ( indices.Count == 0 )
				{
					continue;
				}

				if ( hasSkeleton )
				{
					var skin = new Skin[vertexCount];
					for ( int i = 0; i < vertexCount; i++ )
					{
						skin[i] = new Skin { V = vertices[i], Weights = new Vector4( 1, 0, 0, 0 ) };
					}

					ReadSkinWeights( zone, part, skin, 0, boneCount );
					// The world AK's remaining slots are optional attachments.
					if ( character || prop.Name == "weapon_ak47_tactical" && slot < 3 )
					{
						_parts.Add( (material, vertices, indices.ToArray(), skin.Select( s => s.Indices ).ToArray(), skin.Select( s => s.Blend ).ToArray()) );
					}

					mesh.CreateVertexBuffer( vertexCount, skin.AsSpan() );
				}
				else
				{
					mesh.CreateVertexBuffer( vertexCount, vertices.AsSpan() );
				}

				mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
				mesh.CreateIndexBuffer( indices.Count, indices );
				builder.AddMesh( mesh );
			}
			if ( triangles.Count == 0 )
			{
				throw new InvalidDataException( prop.Name );
			}

			builder.WithViewBounds( BBox.FromPoints( points ) ).WithHullBounds( BBox.FromPoints( points ) );
			if ( needsCollision )
			{
				builder.AddCollisionMesh( points, triangles, faceMaterials );
			}

			if ( hasSkeleton )
			{
				string prefix = prop.Name switch
				{
					"sentry_minigun" => "minigun_spin_",
					_ when prop.Name.StartsWith( "viewmodel_" ) => prop.Name + "_",
					_ => null
				};
				if ( prefix != null )
				{
					foreach ( var a in catalog.Anims.Where( x => x.Name.StartsWith( prefix ) ).Take( 80 ) )
					{
						var data = zone.Decode( a );
						int[] tracks = bones.Select( x => Array.IndexOf( data.Names, x ) ).ToArray();
						if ( tracks.All( x => x < 0 ) )
						{
							continue;
						}

						var anim = builder.AddAnimation( a.Name, data.Rate ).WithLooping( (zone.Data[a.At + 20] & 1) != 0 );
						var frame = new Transform[boneCount];
						for ( int f = 0; f < data.Frames; f++ )
						{
							for ( int i = 0; i < boneCount; i++ )
							{
								frame[i] = tracks[i] < 0 ? bind[i] : Key( data, f * data.Names.Length + tracks[i] );
							}

							anim.AddFrame( frame.AsSpan() );
						}
					}
				}
			}
			return builder.Create();
		}
	}
}

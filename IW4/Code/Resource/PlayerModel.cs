namespace IW4;

public sealed partial class MW2Mount
{
	// An outfit uses a matching body and head from the same multiplayer zone.
	static readonly (string Title, string Body, string Head)[] Outfits =
	{
		("TF 141 Desert", "desert_tf141_assault_a", "tf141_desert_a"),
		("OpFor", "opforce_arab_assault_a", "opforce_arab_a"),
		("TF 141 Forest", "forest_tf141_assault_a", "tf141_forest_a"),
		("Airborne", "airborne_assault_a", "airborne_a"),
		("SEALs", "seal_udt_assault_a", "seal_udt_a"),
		("TF 141 Arctic", "tf141_assault_a", "tf141_arctic_a"),
		("Arctic OpFor", "opforce_arctic_assault_a", "opforce_arctic_a"),
		("Militia", "militia_assault_aa_blk", "militia_ba_blk"),
		("Rangers", "us_army_assault_a", "us_army_a")
	};

	void RegisterPlayers( MountContext context, ZoneIndex[] zones )
	{
		var choices = new Dictionary<string, string>();
		foreach ( var (title, body, head) in Outfits )
		{
			var catalog = zones.Select( z => z.Catalog ).FirstOrDefault( c =>
				c.Models.Any( p => p.Name == "mp_body_" + body && p.SurfaceOffset != 0 ) &&
				c.Models.Any( p => p.Name == "head_" + head && p.SurfaceOffset != 0 ) );
			if ( catalog == null )
			{
				continue;
			}

			string path = $"players/{body}";
			string folder = $"mount://mw2/models/{catalog.Name}/";
			var model = new PlayerModel( folder + $"mp_body_{body}.vmdl", folder + $"head_{head}.vmdl" );
			context.Add( ResourceType.Model, path, model );
			choices.Add( title, $"mount://mw2/{path}.vmdl" );
		}

		if ( choices.Count > 0 )
		{
			var tool = new PlayerSelector( choices );
			tool.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, "entities/player_models.prefab", tool );
		}
	}

	sealed class PlayerSelector( Dictionary<string, string> choices ) : ResourceLoader<MW2Mount>
	{
		PrefabFile prefab;

		protected override object Load()
		{
			const string title = "MW2 Player Models";
			var builder = new PrefabBuilder().WithName( Path )
				.WithMetadata( "Title", title )
				.WithMetadata( "Group", Host.Title )
				.WithMetadata( "PreviewModel", choices.Values.First() );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
				var tool = root.AddComponent<IW4PlayerTool>();
				tool.DisplayName = title;
				tool.PreferredSlot = 5;
				tool.UsesAmmo = tool.UsesClips = false;
				tool.PrimaryAutomatic = tool.SecondaryAutomatic = false;
				tool.PrimaryDelay = tool.SecondaryDelay = .2f;
				tool.UsableByNpcs = false;
				tool.Names = choices.Keys.ToArray();
				tool.Models = choices.Values.ToArray();
			}
			return prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			PrefabBuilder.Destroy( prefab );
			prefab = null;
			base.Shutdown();
		}
	}

	// Rebind the mesh once on load so the ordinary Sandbox animation graph
	// can pose it, including movement, crouching and different weapon holds.
	sealed class PlayerModel( string bodyPath, string headPath ) : ResourceLoader<MW2Mount>
	{
		static string Target( string joint )
		{
			string side = joint.EndsWith( "_le" ) ? "_L" : "_R";
			string name = joint.EndsWith( "_le" ) || joint.EndsWith( "_ri" ) ? joint[..^3] : joint;
			return name switch
			{
				"j_mainroot" or "pelvis" => "pelvis",
				"j_spinelower" => "spine_0",
				"j_spineupper" => "spine_1",
				"j_spine4" => "spine_2",
				"j_neck" => "neck_0",
				"j_head" => "head",
				"j_clavicle" => "clavicle" + side,
				"j_shoulder" => "arm_upper" + side,
				"j_elbow" => "arm_lower" + side,
				"j_wrist" => "hand" + side,
				"j_hip" => "leg_upper" + side,
				"j_knee" => "leg_lower" + side,
				"j_ankle" => "ankle" + side,
				"j_ball" => "ball" + side,
				_ => null
			};
		}

		protected override object Load()
		{
			var human = Model.Load( "models/citizen_human/human.vmdl" );
			var builder = Model.Builder.WithName( Path );
			var targets = new Dictionary<string, int>();
			for ( int i = 0; i < human.BoneCount; i++ )
			{
				string name = human.GetBoneName( i );
				targets[name] = i;
				var bind = human.GetBoneTransform( i );
				int parent = human.GetBoneParent( i );
				builder.AddBone( name, bind.Position, bind.Rotation, parent < 0 ? null : human.GetBoneName( parent ) );
			}

			var bounds = BBox.FromPositionAndSize( Vector3.Up * 36, 90 );
			var body = Model.Load( bodyPath );
			var head = Model.Load( headPath );
			var spine = body.GetBoneTransform( Enumerable.Range( 0, body.BoneCount ).First( i => body.GetBoneName( i ) == "j_spine4" ) );
			AddPart( body, bodyPath, Transform.Zero );
			AddPart( head, headPath, spine );
			return builder.WithViewBounds( bounds ).WithHullBounds( bounds ).Create();

			void AddPart( Model source, string path, Transform origin )
			{
				var joints = new byte[source.BoneCount];
				var corrections = new Transform[source.BoneCount];
				for ( int i = 0; i < source.BoneCount; i++ )
				{
					int parent = source.GetBoneParent( i );
					string target = Target( source.GetBoneName( i ) );
					if ( target == null && parent >= 0 )
					{
						// Equipment, face and finger joints follow the nearest mapped joint.
						joints[i] = joints[parent];
						corrections[i] = corrections[parent];
						continue;
					}

					int index = targets[target ?? "pelvis"];
					joints[i] = checked((byte)index);
					var src = origin.PointToWorld( source.GetBoneTransform( i ).Position );
					var dst = human.GetBoneTransform( index ).Position;
					var turn = Rotation.Identity;
					// The two rest poses have different elbow bends. Align each
					// limb to its next joint before transferring the skin weights.
					string tip = target switch
					{
						"arm_upper_L" or "arm_upper_R" => "j_elbow",
						"arm_lower_L" or "arm_lower_R" => "j_wrist",
						"leg_upper_L" or "leg_upper_R" => "j_knee",
						"leg_lower_L" or "leg_lower_R" => "j_ankle",
						_ => null
					};
					if ( tip != null )
					{
						tip += target.EndsWith( "_L" ) ? "_le" : "_ri";
						int end = Enumerable.Range( 0, source.BoneCount ).FirstOrDefault( j => source.GetBoneName( j ) == tip, -1 );
						if ( end >= 0 )
						{
							var from = origin.PointToWorld( source.GetBoneTransform( end ).Position ) - src;
							var to = human.GetBoneTransform( targets[Target( tip )] ).Position - dst;
							turn = Rotation.FromToRotation( from.Normal, to.Normal );
						}
					}
					corrections[i] = new Transform( dst - turn * src, turn ).ToWorld( origin );
				}

				var loader = (PropLoader)Host.GetByPath( path );
				foreach ( var (material, vertices, indices, bones, weights) in loader )
				{
					var skin = new Skin[vertices.Length];
					for ( int i = 0; i < vertices.Length; i++ )
					{
						var b = bones[i];
						var w = weights[i];
						var v = vertices[i];
						var pos = v.Position;
						v.Position = (corrections[b.r].PointToWorld( pos ) * w.r + corrections[b.g].PointToWorld( pos ) * w.g
							+ corrections[b.b].PointToWorld( pos ) * w.b + corrections[b.a].PointToWorld( pos ) * w.a) / 255f;
						var rotation = corrections[b.r].Rotation;
						v.Normal = rotation * v.Normal;
						v.Tangent = new Vector4( rotation * new Vector3( v.Tangent.x, v.Tangent.y, v.Tangent.z ), v.Tangent.w );
						skin[i] = new Skin { V = v, Indices = new Color32( joints[b.r], joints[b.g], joints[b.b], joints[b.a] ), Blend = w };
					}

					var mesh = new Mesh( material ) { Bounds = bounds };
					mesh.CreateVertexBuffer( skin.Length, skin.AsSpan() );
					mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
					builder.AddMesh( mesh );
				}
			}
		}
	}
}

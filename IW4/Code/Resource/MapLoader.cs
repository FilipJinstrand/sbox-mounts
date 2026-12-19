using System.Globalization;

namespace IW4;

public sealed partial class MW2Mount
{
	sealed class MapLoader( MW2Mount owner, Zone.Catalog catalog ) : SceneLoader<MW2Mount>
	{
		public override string Title => catalog.Name switch
		{
			"mp_boneyard" => "Scrapyard",
			"mp_brecourt" => "Wasteland",
			"mp_checkpoint" => "Karachi",
			"mp_nightshift" => "Skidrow",
			"mp_subbase" => "Sub Base",
			_ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase( catalog.Name[3..] )
		};
		static void Render( string name, string path, Vector3 position, Rotation rotation, float scale, bool solid )
		{
			var model = Model.Load( path );
			if ( model is null || model.IsError )
			{
				return;
			}

			var obj = new GameObject( true, name ) { WorldPosition = position, WorldRotation = rotation, WorldScale = Vector3.One * scale };
			obj.AddComponent<ModelRenderer>().Model = model;
			if ( !solid )
			{
				return;
			}

			var collider = obj.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}

		protected override void BuildScene()
		{
			var zone = owner.GetZone( catalog.Name );
			Render( "IW4 World", "mount://mw2/world/" + catalog.Name + ".vmdl", Vector3.Zero, Rotation.Identity, 1, true );
			MapClimate.For( catalog.Name ).Apply( catalog.Name );
			AddSpawns( zone );
			AddModels( zone );
		}

		void AddSpawns( Zone zone )
		{
			int count = 0;
			foreach ( var point in zone.DeathmatchSpawns( catalog ) )
			{
				var p = point.Position;
				var spawn = new GameObject( true, $"Spawn {++count}" )
				{
					WorldPosition = new Vector3( p.X, p.Y, p.Z + 6 ),
					WorldRotation = Rotation.FromYaw( point.Angles.Y )
				};
				// The static cardboard box here overlaps the standing hull.
				// Step forward into the same aisle, keeping the authored heading.
				if ( catalog.Name == "mp_highrise" && p == new System.Numerics.Vector3( 220, 7596, 2832 ) )
				{
					spawn.WorldPosition += spawn.WorldRotation.Forward * 16;
				}

				spawn.AddComponent<SpawnPoint>();
			}

			if ( count == 0 )
			{
				var fallback = new GameObject( true, "Spawn 1" ) { WorldPosition = Vector3.Up * 128 };
				fallback.AddComponent<SpawnPoint>();
			}
		}

		void AddModels( Zone zone )
		{
			foreach ( var instance in zone.Instances( catalog ) )
			{
				int offset = instance.Offset;
				float scale = instance.Dynamic ? 1 : zone.ReadFloat( offset + 48 );
				var position = Vec( zone, instance.Dynamic ? offset + 20 : offset );
				if ( !(scale > 0 && scale < 200) || !float.IsFinite( position.Length ) || position.Length > 100000 )
				{
					continue;
				}

				var rotation = instance.Dynamic
					? new Rotation( zone.ReadFloat( offset + 4 ), zone.ReadFloat( offset + 8 ), zone.ReadFloat( offset + 12 ), zone.ReadFloat( offset + 16 ) ).Normal
					: Rotation.LookAt( Vec( zone, offset + 12 ), Vec( zone, offset + 36 ) );
				Place( instance.Model.Name, position, rotation, scale );
			}

			foreach ( var model in zone.ScriptModels( catalog ) )
			{
				var p = model.Position;
				var a = model.Angles;
				Place( model.Name, new Vector3( p.X, p.Y, p.Z ), Rotation.From( new Angles( a.X, a.Y, a.Z ) ), 1 );
			}
		}

		void Place( string name, Vector3 position, Rotation rotation, float scale )
		{
			bool solid = !name.Contains( "foliage" ) && !name.Contains( "grass" );
			Render( name, $"mount://mw2/models/{catalog.Name}/{name}.vmdl", position, rotation, scale, solid );
		}
	}
}

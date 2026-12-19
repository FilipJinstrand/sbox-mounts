namespace IW4;

public sealed partial class MW2Mount
{
	sealed class WeaponPrefab( Weapon weapon, FirstPerson rig ) : ResourceLoader<MW2Mount>
	{
		string ModelPath => $"mount://mw2/weapons/{weapon.Name}.vmdl";
		string ViewPath => $"mount://mw2/viewmodels/{weapon.Name}.vmdl";
		PrefabFile prefab;

		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			switch ( name )
			{
				case "reserve.ammo":
					type = ResourceType.GameResource;
					return new Reserve( weapon.Title, rig.MaxReserve );
				case "fire.sound":
					type = ResourceType.GameResource;
					return new Shot( weapon.Shot );
				case "view.prefab":
					type = ResourceType.PrefabFile;
					return new Presentation( ViewPath, true );
				case "world.prefab":
					type = ResourceType.PrefabFile;
					return new Presentation( ModelPath, false, weapon.GripOffset );
				default:
					return base.ResolveChild( name, out type );
			}
		}

		protected override object Load()
		{
			var builder = new PrefabBuilder().WithName( Path )
				.WithMetadata( "Title", weapon.Title )
				.WithMetadata( "Group", Host.Title )
				.WithMetadata( "PreviewModel", ModelPath );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var root = new GameObject( true, weapon.Title ) { NetworkMode = NetworkMode.Object };
				var pickup = root.AddComponent<ModelRenderer>();
				pickup.Model = Model.Load( ModelPath );
				var box = root.AddComponent<BoxCollider>();
				box.Center = pickup.Model.Bounds.Center;
				box.Scale = pickup.Model.Bounds.Size;
				root.AddComponent<Rigidbody>();

				var gun = root.AddComponent<IW4Weapon>();
				bool pistol = weapon.Id is "usp" or "glock" or "beretta" or "deserteagle";
				bool shotgun = weapon.Id == "aa12";
				gun.DisplayName = weapon.Title;
				gun.PreferredSlot = pistol ? 1 : shotgun ? 3 : 2;
				gun.SlotOrder = Array.IndexOf( Weapons, weapon ) + 1;
				gun.HoldType = pistol ? "pistol" : shotgun ? "shotgun" : "rifle";
				if ( !Application.IsDedicatedServer )
				{
					gun.DisplayIcon = Texture.Load( $"mount://mw2/images/hud_{weapon.Icon}.iwi.vtex", true );
				}

				gun.ViewModelPrefab = GameObject.GetPrefab( $"{Path}/view.prefab" );
				gun.WorldModelPrefab = GameObject.GetPrefab( $"{Path}/world.prefab" );
				gun.ViewPath = ViewPath;
				rig.Configure( gun );
				gun.Burst = weapon.Id is "m16" or "famas";
				gun.PrimaryAutomatic = !gun.Burst && weapon.Id is not ("usp" or "beretta" or "deserteagle" or "fal");
				gun.UsesAmmo = true;
				gun.UsesClips = true;
				gun.AutoReload = true;
				gun.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{Path}/reserve.ammo" );
				gun.AttackSound = GameResource.Load<SoundEvent>( $"{Path}/fire.sound" );
			}
			return prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			PrefabBuilder.Destroy( prefab );
			prefab = null;
			base.Shutdown();
		}

		sealed class Reserve( string title, int reserve ) : ResourceLoader<MW2Mount>
		{
			protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = reserve };
		}

		sealed class Shot( string name ) : ResourceLoader<MW2Mount>
		{
			protected override object Load()
			{
				var file = SoundFile.Load( $"mount://mw2/shots/weapons/{name}.wav.vsnd" );
				if ( file == null || file.IsError )
				{
					return null;
				}

				return new SoundEvent
				{
					Sounds = new() { file },
					Volume = .74f,
					Pitch = new RangedFloat( .98f, 1.02f ),
					ReverbEnabled = false
				};
			}
		}

		sealed class Presentation( string path, bool view, Vector3 offset = default ) : ResourceLoader<MW2Mount>
		{
			PrefabFile prefab;

			protected override object Load()
			{
				var builder = new PrefabBuilder().WithName( Path );
				using ( builder.Scope() )
				{
					Game.ActiveScene.Enabled = false;
					var root = new GameObject( true, view ? "View model" : "Held model" ) { NetworkMode = NetworkMode.Never };
					var renderer = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>();
					renderer.Model = Model.Load( path );
					renderer.LocalPosition = offset;
					renderer.UseAnimGraph = false;
					if ( view )
					{
						root.Tags.Add( "firstperson" );
						renderer.GameObject.Tags.Add( "firstperson" );
						renderer.RenderOptions.Game = false;
						renderer.RenderOptions.Overlay = false;
						renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
					}

					var presentation = root.AddComponent<BaseWeaponModel>();
					presentation.Renderer = renderer;
					renderer.CreateAttachments = true;
					presentation.MuzzleGameObject = renderer.GetAttachmentObject( "flash" );
					presentation.ShellEjectGameObject = renderer.GetAttachmentObject( "brass" );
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
	}
}

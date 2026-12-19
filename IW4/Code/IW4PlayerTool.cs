namespace IW4;

// The selector lives in the Weapons menu. The outfit belongs to the player
// so it remains visible after switching back to a gun.
public sealed class IW4PlayerTool : BaseCombatWeapon
{
	[Property] public string[] Names { get; set; }
	[Property] public string[] Models { get; set; }
	int selected = -1;
	IW4Outfit outfit;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( selected < 0 )
		{
			Select( 0 );
		}
	}

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( PrimaryDelay );
		Select( (selected + 1) % Models.Length );
	}

	public override void SecondaryAttack()
	{
		SetNextSecondaryFire( SecondaryDelay );
		Select( selected <= 0 ? Models.Length - 1 : selected - 1 );
	}

	protected override void Think()
	{
		if ( Input.Pressed( "Reload" ) )
		{
			Restore();
		}
	}

	void Select( int index )
	{
		if ( Owner is not { } player || !player.Renderer.IsValid() || player.IsProxy )
		{
			return;
		}

		var model = Model.Load( Models[index] );
		if ( model == null || model.IsError )
		{
			return;
		}

		outfit = player.GameObject.GetOrAddComponent<IW4Outfit>();
		outfit.Wear( player, model );
		selected = index;
	}

	void Restore()
	{
		if ( outfit.IsValid() )
		{
			outfit.Destroy();
		}
		selected = -1;
	}

	protected override void OnRemoved( BaseInventoryComponent inventory )
	{
		Restore();
		base.OnRemoved( inventory );
	}

	protected override void OnDestroy()
	{
		Restore();
		base.OnDestroy();
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		string name = selected < 0 ? "Sandbox avatar" : Names[selected];
		var label = $"{name}    •    LMB next    RMB previous    R reset    B view";
		painter.Text( label, new Rect( crosshair.x - 280, crosshair.y + 55, 560, 36 ) );
	}
}

public sealed class IW4Outfit : Component
{
	readonly Dictionary<SkinnedModelRenderer, bool> originals = new();
	PlayerController player;
	SkinnedModelRenderer costume;

	internal void Wear( PlayerController owner, Model model )
	{
		player = owner;
		var body = owner.Renderer;
		if ( !costume.IsValid() )
		{
			var child = new GameObject( body.GameObject, true, "MW2 outfit" ) { NetworkMode = NetworkMode.Never };
			costume = child.AddComponent<SkinnedModelRenderer>();
		}

		costume.Model = model;
		costume.BoneMergeTarget = body;
		OnUpdate();
	}

	protected override void OnUpdate()
	{
		if ( !player.IsValid() || !player.Renderer.IsValid() || !costume.IsValid() )
		{
			Destroy();
			return;
		}

		var body = player.Renderer;
		foreach ( var mesh in body.GetComponentsInChildren<SkinnedModelRenderer>( true ) )
		{
			if ( mesh != costume && (mesh == body || mesh.BoneMergeTarget == body) )
			{
				originals.TryAdd( mesh, mesh.RenderOptions.Game );
				mesh.RenderOptions.Game = false;
			}
		}

		costume.RenderType = player.ThirdPerson ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.ShadowsOnly;
	}

	protected override void OnDestroy()
	{
		foreach ( var (mesh, visible) in originals )
		{
			if ( mesh.IsValid() )
			{
				mesh.RenderOptions.Game = visible;
			}
		}
		if ( costume.IsValid() )
		{
			costume.GameObject.Destroy();
		}
	}
}

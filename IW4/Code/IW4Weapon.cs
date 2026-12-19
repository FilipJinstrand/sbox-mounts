namespace IW4;

// The engine inventory owns pickup, ammo, firing, hit detection and reloads.
// The mounted rig supplies the first-person sequences and their sound markers.
public sealed class IW4Weapon : BaseCombatWeapon
{
	[Property] public string ViewPath { get; set; }
	[Property] public float TacticalTime { get; set; }
	[Property] public float EmptyTime { get; set; }
	[Property] public bool Burst { get; set; }
	[Property] public float AimInTime { get; set; }
	[Property] public float AimOutTime { get; set; }
	[Property] public float AimFovScale { get; set; }
	[Property] public Vector2 CrouchSpread { get; set; }
	[Property] public float AimSpread { get; set; }
	[Property] public Vector4 HipKick { get; set; }
	[Property] public Vector4 AimKick { get; set; }
	[Property] public float StrafeTilt { get; set; }
	[Property] public Vector3 CrouchOffset { get; set; }

	SkinnedModelRenderer view;
	readonly List<(string Clip, float Time, SoundEvent Sound)> cues = new();
	SoundHandle handling;
	TimeSince started;
	float duration;
	float lastTime;
	float aim;
	int remaining;

	Vector2 recoil;
	Vector2 kickVelocity;
	float movement;
	float strafe;
	float crouch;
	float step;

	public override Vector2 CurrentSpread
	{
		get
		{
			if ( Owner is not { } player )
			{
				return base.CurrentSpread;
			}

			float low = player.IsDucking ? CrouchSpread.x : Ballistics.SpreadBase.x;
			float high = player.IsDucking ? CrouchSpread.y : Ballistics.SpreadBase.x + Ballistics.SpreadGrowth.x;
			float moving = player.IsAirborne ? 1 : movement * .6f;
			float spread = low + (high - low) * Math.Clamp( SpreadBloom + moving, 0, 1 );
			return new Vector2( spread + (AimSpread - spread) * aim );
		}
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( aim < .5f || Owner is { ThirdPerson: true } )
		{
			base.DrawHud( painter, crosshair );
		}
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		UpdatePickup();
	}

	protected override void OnParentChanged( GameObject oldParent, GameObject newParent )
	{
		base.OnParentChanged( oldParent, newParent );
		UpdatePickup();
	}

	void UpdatePickup()
	{
		if ( GetComponent<ModelRenderer>( true ) is { } renderer )
		{
			renderer.Enabled = !IsHeld;
		}
	}

	protected override bool WantsPrimaryAttack() => remaining > 0 || base.WantsPrimaryAttack();
	protected override bool WantsSecondaryAttack() => false;

	protected override bool WantsReload()
	{
		// Start the empty animation once the last shot clears, even if the
		// player released the trigger or is still holding the sights up.
		return base.WantsReload() || (AutoReload && Clip1 == 0 && Ammo1 > 0 && NextPrimaryFire <= 0);
	}

	public override void PrimaryAttack()
	{
		base.PrimaryAttack();
		if ( Burst )
		{
			remaining = remaining == 0 ? 2 : remaining - 1;
			if ( remaining == 0 || Clip1 == 0 )
			{
				remaining = 0;
				SetNextPrimaryFire( PrimaryDelay + .2f );
			}
		}

		ReloadTime = Clip1 == 0 ? EmptyTime : TacticalTime;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents )
		{
			Play( aim > .5f ? "ads_fire" : "fire" );
			if ( view.IsValid() )
			{
				var kick = aim > .5f ? AimKick : HipKick;
				static float Sample( float low, float high ) => low + (high - low) * Random.Shared.NextSingle();
				kickVelocity += new Vector2( -Sample( kick.x, kick.y ), Sample( kick.z, kick.w ) * .45f );
			}
		}
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		view = ViewModel?.GetComponent<BaseWeaponModel>()?.Renderer;
		if ( !view.IsValid() )
		{
			return;
		}

		view.RenderOptions.Overlay = Owner is { ThirdPerson: false };
		cues.Clear();
		if ( Sandbox.Mounting.Directory.Get( "mw2" )?.GetByPath( ViewPath ) is IEnumerable<(string, string, float)> events )
		{
			var sounds = new Dictionary<string, SoundEvent>();
			foreach ( var (clip, alias, time) in events )
			{
				if ( HandlingPath( alias ) is not string path )
				{
					continue;
				}

				if ( !sounds.TryGetValue( path, out var sound ) )
				{
					sounds[path] = sound = SoundFor( path );
				}
				if ( sound != null )
				{
					cues.Add( (clip, time, sound) );
				}
			}
		}
		Play( IsReloading ? ReloadClip : "pullout" );
	}

	string ReloadClip => Clip1 == 0 ? "reload_empty" : "reload";

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		remaining = 0;
		Play( ReloadClip );
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		Play( "idle" );
	}

	protected override void OnReloadCancelled()
	{
		handling?.Stop( .02f );
		base.OnReloadCancelled();
		Play( "idle" );
	}

	protected override void OnHolstered()
	{
		StopPresentation();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		StopPresentation();
		base.OnDisabled();
	}

	void StopPresentation()
	{
		handling?.Stop( .02f );
		cues.Clear();
		view = null;
		remaining = 0;
		aim = 0;
		if ( Owner is { } player && recoil.LengthSquared > 0 )
		{
			MoveAim( player, -recoil );
		}
		recoil = kickVelocity = Vector2.Zero;
		movement = strafe = crouch = step = 0;
	}

	void Play( string name )
	{
		if ( !view.IsValid() )
		{
			return;
		}

		view.Sequence.Blending = name is "reload" or "reload_empty" || view.Sequence.Name is "reload" or "reload_empty";
		view.Sequence.Name = name;
		view.Sequence.Looping = name is "idle" or "sprint_loop";
		view.Sequence.PlaybackRate = name == "sprint_loop" ? .65f : 1;
		view.Sequence.Time = 0;
		started = 0;
		lastTime = -1;
		duration = view.Sequence.Duration;
		if ( name is "reload" or "reload_empty" && ReloadTime > 0 )
		{
			view.Sequence.PlaybackRate = duration / ReloadTime;
			duration = ReloadTime;
		}
		PlayCues( 0 );
	}

	void PlayCues( float progress )
	{
		foreach ( var cue in cues )
		{
			if ( cue.Clip != view.Sequence.Name || cue.Time <= lastTime || cue.Time > progress )
			{
				continue;
			}

			handling = GameObject.PlaySound( cue.Sound );
			handling.SpacialBlend = 0;
			handling.Volume = .45f;
		}
		lastTime = progress;
	}

	static void MoveAim( PlayerController player, Vector2 delta )
	{
		var eye = player.EyeAngles;
		eye.pitch = Math.Clamp( eye.pitch + delta.x, -89f, 89f );
		eye.yaw += delta.y;
		player.EyeAngles = eye;
	}

	void UpdateHandling( PlayerController player )
	{
		// Exact critically damped spring step. Apply just the difference so
		// the player keeps control of the aim while the weapon settles.
		const float frequency = 14;
		float dt = Time.Delta;
		float decay = MathF.Exp( -frequency * dt );
		var change = (kickVelocity + recoil * frequency) * dt;
		var next = (recoil + change) * decay;
		kickVelocity = (kickVelocity - change * frequency) * decay;
		if ( (next - recoil).LengthSquared > 0 )
		{
			MoveAim( player, next - recoil );
		}
		recoil = next;

		var velocity = player.Velocity.WithZ( 0 );
		float speed = MathF.Max( player.WalkSpeed, 1 );
		float blend = 1 - MathF.Exp( -10 * dt );
		float travel = player.IsAirborne ? 0 : Math.Clamp( velocity.Length / speed, 0, 1 );
		float side = Vector3.Dot( velocity, Rotation.FromYaw( player.EyeAngles.yaw ).Left ) / speed;
		movement += (travel - movement) * blend;
		strafe += (Math.Clamp( side, -1, 1 ) - strafe) * blend;
		crouch += ((player.IsDucking ? 1 : 0) - crouch) * blend;
		// One complete left/right stride per second at walking speed.
		// Sprint already contains its own authored motion.
		if ( !player.IsAirborne )
		{
			step = (step + dt * travel * MathF.Tau) % MathF.Tau;
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !view.IsValid() || Owner is not { } player )
		{
			return;
		}

		view.RenderOptions.Game = false;
		view.RenderOptions.Overlay = !player.ThirdPerson;
		var current = view.Sequence.Name;
		bool pulling = current == "pullout" && started < duration;
		bool aiming = !IsReloading && !pulling && Input.Down( "attack2" );
		aim = Math.Clamp( aim + Time.Delta * (aiming ? 1 / AimInTime : -1 / AimOutTime), 0, 1 );
		UpdateHandling( player );
		PlayCues( duration > 0 ? Math.Clamp( started / duration, 0, 1 ) : 1 );
		if ( IsReloading || pulling || (current is "fire" or "ads_fire" && started < duration) )
		{
			return;
		}

		bool running = player.RunByDefault != Input.Down( player.AltMoveButton );
		bool sprint = running && !player.IsDucking && !player.IsAirborne && player.Velocity.WithZ( 0 ).Length > player.WalkSpeed;
		if ( aim > 0 )
		{
			var clip = aiming ? "ads_up" : "ads_down";
			if ( current != clip )
			{
				Play( clip );
			}
			view.Sequence.PlaybackRate = 0;
			view.Sequence.Time = (aiming ? aim : 1 - aim) * duration;
		}
		else if ( sprint && !Input.Down( "attack1" ) )
		{
			if ( current == "sprint_in" && started >= duration )
			{
				Play( "sprint_loop" );
			}
			else if ( current is not ("sprint_in" or "sprint_loop") )
			{
				Play( "sprint_in" );
			}
		}
		else if ( current is "sprint_loop" or "sprint_in" )
		{
			Play( "sprint_out" );
		}
		else if ( current != "idle" && (current != "sprint_out" || started >= duration) )
		{
			Play( "idle" );
		}
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView cameraView )
	{
		if ( Owner is { ThirdPerson: false } )
		{
			cameraView.FieldOfView *= 1 + (AimFovScale - 1) * aim;
		}
		base.ModifyCamera( camera, ref cameraView );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView cameraView )
	{
		base.PlaceViewModel( camera, cameraView );
		if ( view.IsValid() )
		{
			// IW4 viewhands are authored with the eye 60 units above the root.
			float hip = 1 - aim;
			float walk = view.Sequence.Name is "sprint_in" or "sprint_loop" or "sprint_out" ? 0 : movement * hip;
			var offset = new Vector3( 1.6f, -.35f, -.65f ) * hip + CrouchOffset * (crouch * hip);
			offset.y += .22f * MathF.Sin( step ) * walk;
			offset.z += .14f * MathF.Cos( step * 2 ) * walk;
			// Roll about the eye, not the root under the player's feet.
			view.LocalRotation = Rotation.FromRoll( strafe * StrafeTilt * hip );
			view.LocalPosition = offset + view.LocalRotation * (Vector3.Down * 60);
		}
	}

	internal static SoundEvent SoundFor( string path )
	{
		var file = SoundFile.Load( $"mount://mw2/sound/{path}.wav.vsnd" );
		return file is { IsError: false } ? new SoundEvent { Sounds = new() { file }, Volume = 1 } : null;
	}

	// Sound aliases on the animation timeline sometimes use a different
	// spelling or share a recording with another weapon.
	static string HandlingPath( string alias )
	{
		if ( !alias.StartsWith( "weap_" ) || !alias.EndsWith( "_plr" ) )
		{
			return null;
		}

		string cue = alias[5..^4].Replace( "_chamber_close", "_chamber" );
		int split = cue.LastIndexOf( '_' );
		if ( split < 1 )
		{
			return null;
		}

		string action = cue[(split + 1)..];
		if ( cue == "de50_clift" )
		{
			// The Desert Eagle has a lift marker but no separate lift sample.
			return "foley/wpfoly_usp_reload_lift_v1";
		}
		if ( action is not ("clipin" or "clipout" or "chamber" or "lift" or "hit") )
		{
			return null;
		}

		string family = cue[..split] switch
		{
			"usp45" => "usp",
			"m9" => "beretta9mm",
			"fnfal" => "fal",
			var name => name
		};
		if ( family == "m4carbine" )
		{
			return $"foley/wpfoly_m4reload_{action}_v10";
		}

		int take = (family, action) switch
		{
			("ak47", "clipout" ) => 5,
			("ak47", _ ) => 4,
			("usp", "clipout" ) or ("beretta9mm", _ ) => 2,
			_ => 1
		};
		return $"foley/wpfoly_{family}_reload_{action}_v{take}";
	}
}

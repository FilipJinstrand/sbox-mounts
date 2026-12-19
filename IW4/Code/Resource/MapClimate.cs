namespace IW4;

public sealed partial class MW2Mount
{
	// Fog parameters come from each map's createart settings. Use the
	// worldspawn sunlight where specified and approximate the sky in s&box.
	sealed record MapClimate( string Sky, string Recording, float Pitch, float Yaw,
		float Intensity, Color Sun, float Near, float HalfDistance, Color Haze )
	{
		public static MapClimate For( string map ) => map switch
		{
			"mp_afghan" => new( "day_01", "amb_dcemp_dry.mp3",
				53, -32, 1.3f, new( 1f, 0.91f, 0.76f ),
				0, 5212, new( 0.627f, 0.718f, 0.745f, 0.389f ) ),
			"mp_boneyard" => new( "overcast_01", "amb_dcemp_dry.mp3",
				50, 45, 1.3f, new( 1f, 0.918f, 0.757f ),
				155, 299, new( 0.231f, 0.282f, 0.302f, 0.445f ) ),
			"mp_brecourt" => new( "overcast_02", "amb_mp_rural.wav",
				38, -32, 1.1f, new( 1f, 0.96f, 0.85f ),
				644, 7774, new( 0.922f, 0.937f, 0.996f, 0.497f ) ),
			"mp_checkpoint" => new( "sunrise_01", "amb_roadkill_l3_lr_2.mp3",
				45, 25, 1.3f, new( 1f, 0.77f, 0.51f ),
				99, 4226, new( 0.482f, 0.478f, 0.502f, 0.335f ) ),
			"mp_derail" => new( "overcast_02", "amb_contingency_0_b.mp3",
				46, -32, 1.3f, new( 1f, 0.98f, 0.93f ),
				1149, 6581, new( 1f, 1f, 1f, 0.095f ) ),
			"mp_estate" => new( "day_01", "amb_estate_forest_lr.mp3",
				40, -32, 1.16f, new( 1f, 0.94f, 0.83f ),
				592, 8193, new( 0.32f, 0.395f, 0.519f, 0.53f ) ),
			"mp_favela" => new( "day_01", "amb_favela_slum_2.mp3",
				53, -32, 1.1f, new( 1f, 0.98f, 0.93f ),
				270, 11488, new( 0.65f, 0.74f, 0.85f, 0.1f ) ),
			"mp_highrise" => new( "sunrise_01", "amb_office_building_int1.mp3",
				23, -32, 1.2f, new( 1f, 0.77f, 0.57f ),
				5000, 20000, new( 0.369f, 0.341f, 0.271f, 0.41f ) ),
			"mp_invasion" => new( "day_01", "amb_roadkill_l3_lr_2.mp3",
				53, -32, 1.3f, new( 1f, 1f, 0.9f ),
				650, 2544, new( 0.63f, 0.64f, 0.65f, 0.21f ) ),
			"mp_nightshift" => new( "sunrise_01", "amb_roadkill_l3_lr_2.mp3",
				70, 240, 1.6f, new( 1f, 0.89f, 0.667f ),
				1008, 2000, new( 0.224f, 0.337f, 0.259f, 0.12f ) ),
			"mp_quarry" => new( "day_01", "amb_dcemp_dry.mp3",
				53, -32, 1.3f, new( 1f, 0.97f, 0.88f ),
				913, 5270, new( 0.631f, 0.631f, 0.663f, 0.28f ) ),
			"mp_rundown" => new( "sunrise_01", "amb_mp_rural.wav",
				31, -32, 1.1f, new( 1f, 0.84f, 0.66f ),
				867, 10137, new( 0.798f, 0.757f, 0.756f, 0.144f ) ),
			"mp_rust" => new( "sunrise_01", "amb_sandstorm_1.mp3",
				20, -12, 1.5f, new( 0.961f, 0.827f, 0.647f ),
				172, 1707, new( 0.548f, 0.469f, 0.381f, 0.658f ) ),
			"mp_subbase" => new( "overcast_01", "amb_contingency_0_b.mp3",
				42, -32, 0.75f, new( 0.86f, 0.92f, 1f ),
				0, 2228, new( 0.894f, 0.896f, 0.929f, 0.777f ) ),
			"mp_terminal" => new( "day_01", "amb_airport_term0v1.mp3",
				40, -67, 1.55f, new( 1f, 0.99f, 0.97f ),
				582, 15448, new( 0.425f, 0.467f, 0.49f, 0.58f ) ),
			"mp_underpass" => new( "overcast_01", "amb_dcemp_heavy_rain.mp3",
				50, 80, 0.48f, new( 0.8f, 0.85f, 0.96f ),
				328, 3700, new( 0.749f, 0.769f, 0.816f, 0.53f ) ),
			_ => new( "day_01", null, 53, -32, 1, Color.White, 0, 10000, Color.Transparent )
		};

		public void Apply( string map )
		{
			var light = new GameObject( true, "Daylight" );
			light.WorldRotation = Rotation.From( new Angles( Pitch, Yaw, 0 ) );
			var sun = light.AddComponent<DirectionalLight>();
			sun.LightColor = Sun * Intensity;
			sun.SkyColor = Sky switch
			{
				"sunrise_01" => new Color( 0.49f, 0.43f, 0.41f ),
				"overcast_01" when map == "mp_underpass" => new Color( 0.28f, 0.32f, 0.39f ),
				"overcast_01" or "overcast_02" => new Color( 0.46f, 0.5f, 0.56f ),
				_ => new Color( 0.42f, 0.49f, 0.59f )
			};
			sun.Shadows = true;

			var sky = new GameObject( true, "Sky" ).AddComponent<SkyBox2D>();
			if ( Sky == "overcast_01" )
			{
				sky.Tint = map == "mp_underpass" ? new Color( 0.32f, 0.37f, 0.45f ) : new Color( 0.68f, 0.72f, 0.79f );
			}
			sky.SkyMaterial = Material.Load( $"materials/skybox/skybox_{Sky}.vmat" );

			var weather = new GameObject( false, "Map atmosphere" );
			var fog = weather.AddComponent<Fog>();
			fog.FogEnabled = true;
			fog.DistanceEnabled = true;
			fog.HeightEnabled = false;
			fog.SunLightingEnabled = false;
			fog.Mode = Sandbox.Rendering.FogMode.Exponential;
			fog.StartDistance = Near;
			// IW4 gives the distance to half opacity, s&box uses 1 - exp(-1).
			fog.AttenuationDistance = HalfDistance / MathF.Log( 2 );
			fog.MaximumOpacity = Haze.a;
			fog.ColorSource = FogColorSource.Constant;
			fog.Color = Haze.WithAlpha( 1 );

			var atmosphere = weather.AddComponent<MapAtmosphere>();
			atmosphere.Recording = Recording;
			atmosphere.Rain = map == "mp_underpass";
			atmosphere.Snow = map is "mp_derail" or "mp_subbase";
			if ( atmosphere.Rain || atmosphere.Snow )
			{
				AddPrecipitation( weather, atmosphere.Rain );
			}
			weather.Enabled = true;
		}

		static void AddPrecipitation( GameObject weather, bool rain )
		{
			var effect = weather.AddComponent<ParticleEffect>();
			effect.LocalSpace = 0;
			effect.MaxParticles = 1800;
			effect.Lifetime = rain ? 0.68f : 6.5f;
			effect.Damping = 0;
			effect.ApplyShape = true;
			effect.InitialScale = rain ? 1.55f : 8.5f;
			effect.ApplyColor = true;
			effect.Tint = rain ? new Color( 0.8f, 0.87f, 1 ) : Color.White;
			effect.ApplyAlpha = true;
			effect.Alpha = rain ? 0.39f : 0.79f;
			effect.Collision = false;

			var renderer = weather.AddComponent<ParticleSpriteRenderer>();
			renderer.Lighting = false;
			renderer.Additive = rain;
			renderer.Shadows = false;
			renderer.CameraFadeNear = 50;
			renderer.CameraFadeFar = 125;
			renderer.DepthFeather = 2;
			renderer.FaceVelocity = rain;
			renderer.VelocityStretch = rain;
			renderer.StretchTime = 0.015f;
			renderer.StretchLengthLimits = new Vector2( 1, 22 );
		}
	}
}

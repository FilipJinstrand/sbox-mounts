namespace IW4;

// The localized multiplayer aliases share recordings across maps. The
// installed rural track is a WAV even though its alias names an MP3.
public sealed class MapAtmosphere : Component
{
	[Property] public string Recording { get; set; }
	[Property] public bool Rain { get; set; }
	[Property] public bool Snow { get; set; }

	SoundHandle ambience;
	ParticleEffect particles;
	float pending;
	float windTime;
	const int CellSize = 32;
	const int Radius = 16;
	const int Width = Radius * 2 + 1;
	const int Spread = 410;
	readonly float[,] cover = new float[Width, Width];
	(int X, int Y, int Ceiling)? grid;

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || string.IsNullOrEmpty( Recording ) )
		{
			return;
		}

		var file = SoundFile.Load( $"mount://mw2/sound/ambient/{Recording}.vsnd" );
		if ( file is { IsError: false } )
		{
			ambience = Sound.PlayFile( file, volume: 0.08f, pitch: 1, delay: 0, fadeInTime: 0.65f );
			if ( ambience != null )
			{
				ambience.SpacialBlend = 0;
				ambience.DistanceAttenuation = false;
				ambience.OcclusionEnabled = false;
				ambience.ReverbEnabled = false;
			}
		}

		if ( Rain || Snow )
		{
			particles = GetComponent<ParticleEffect>();
			var renderer = GetComponent<ParticleSpriteRenderer>();
			if ( particles.IsValid() && renderer.IsValid() )
			{
				// Runtime sprites do not survive scene serialization.
				var image = Rain ? "rain_drop" : "snowflake_blurred";
				renderer.Sprite = Sprite.FromTexture( Texture.Load( $"mount://mw2/images/{image}.iwi.vtex", true ) );
				particles.OnParticleCreated += StartParticle;
				particles.OnStep += MoveParticle;
				particles.OnPreStep += EmitPrecipitation;
			}
		}
	}

	protected override void OnDisabled()
	{
		ambience?.Stop( 0 );
		ambience = null;
		if ( particles.IsValid() )
		{
			particles.OnPreStep -= EmitPrecipitation;
			particles.OnParticleCreated -= StartParticle;
			particles.OnStep -= MoveParticle;
			particles.Clear();
		}
		grid = null;
		particles = null;
		pending = 0;
	}

	static int Cell( float position ) => (int)MathF.Floor( position / CellSize );

	// Particle steps run in parallel. Sample the static scenery before the
	// workers start and reuse the overlapping rows and columns as we move.
	void SampleCover( Vector3 eye )
	{
		// Wind carries rain under the elevated freeway. Keep nearby roofs
		// as cover and reuse samples while the camera stays on the same level.
		int ceiling = Rain ? (int)MathF.Floor( eye.z / 64 ) * 64 + 448 : 4096;
		int centerX = Cell( eye.x );
		int centerY = Cell( eye.y );
		if ( grid == (centerX, centerY, ceiling) )
		{
			return;
		}

		for ( int x = centerX - Radius; x <= centerX + Radius; x++ )
		{
			for ( int y = centerY - Radius; y <= centerY + Radius; y++ )
			{
				if ( grid is { } old && old.Ceiling == ceiling &&
					Math.Abs( x - old.X ) <= Radius && Math.Abs( y - old.Y ) <= Radius )
				{
					continue;
				}

				var top = new Vector3( (x + 0.5f) * CellSize, (y + 0.5f) * CellSize, ceiling );
				var trace = Scene.Trace.Ray( top, top.WithZ( -4096 ) ).Run();
				cover[Slot( x ), Slot( y )] = trace.Hit ? trace.EndPosition.z : -4096;
			}
		}

		grid = (centerX, centerY, ceiling);
	}

	// Wrap each world cell into a fixed-size sliding window.
	static int Slot( int cell ) => (cell % Width + Width) % Width;

	bool AboveCover( Vector3 point )
	{
		int x = Cell( point.x );
		int y = Cell( point.y );
		return grid is { } center && Math.Abs( x - center.X ) <= Radius &&
			Math.Abs( y - center.Y ) <= Radius && point.z > cover[Slot( x ), Slot( y )];
	}

	void EmitPrecipitation( float delta )
	{
		if ( !Scene.Camera.IsValid() )
		{
			return;
		}

		windTime += delta;
		var eye = Scene.Camera.WorldPosition;
		bool firstFrame = grid == null;
		SampleCover( eye );
		pending += Math.Min( delta, 0.05f ) * (Rain ? 4050 : 280);
		int count = (int)pending;
		pending -= count;

		// Fill the visible volume immediately when the map opens.
		if ( firstFrame )
		{
			count += Rain ? 1200 : 1000;
		}

		count = Math.Min( count, particles.MaxParticles - particles.ParticleCount );
		for ( int i = 0; i < count; i++ )
		{
			var start = eye + new Vector3( Game.Random.Float( -Spread, Spread ), Game.Random.Float( -Spread, Spread ),
				Game.Random.Float( firstFrame ? -90 : 140, 230 ) );
			if ( AboveCover( start ) )
			{
				particles.Emit( start, i / (float)count );
			}
		}
	}

	void StartParticle( Particle p )
	{
		p.StartScale *= 0.55f + 0.75f * p.Rand( 1, 0 );
		p.Velocity = Rain
			? new Vector3( 55 + 20 * p.Rand( 2, 0 ), -28, -660 - 220 * p.Rand( 3, 0 ) )
			: new Vector3( 14, -5, -42 - 35 * p.Rand( 3, 0 ) );
	}

	void MoveParticle( Particle p, float delta )
	{
		if ( !AboveCover( p.Position ) )
		{
			p.Kill();
			return;
		}

		if ( Snow )
		{
			float gust = 12 * MathF.Sin( windTime * 0.8f );
			float phase = windTime * (1 + p.Rand( 2, 0 )) + p.Rand( 4, 0 ) * MathF.Tau;
			p.Velocity = new Vector3( 14 + gust + 10 * MathF.Sin( phase ), 9 * MathF.Cos( phase ), p.Velocity.z );
		}
	}
}

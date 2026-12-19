namespace IW4;

// Bits in MaterialInfo.surfaceTypeBits use the IW4 surface type minus one.
[Flags]
internal enum SurfaceFlags
{
	None = 0,
	Bark = 1 << 0,
	Dirt = 1 << 5,
	Foliage = 1 << 7,
	Glass = 1 << 8,
	Grass = 1 << 9,
	Metal = 1 << 12,
	Mud = 1 << 13,
	Sand = 1 << 17,
	Water = 1 << 19,
	Wood = 1 << 20,
	PaintedMetal = 1 << 27
}

internal static class ImpactSurfaces
{
	// Collision triangles store the index passed to ModelBuilder.AddSurface.
	// Keep the names and matching rules in one place. The first matching row wins.
	static readonly (string Name, SurfaceFlags Flags)[] Surfaces =
	[
		("default", SurfaceFlags.None),
		("metal", SurfaceFlags.Metal | SurfaceFlags.PaintedMetal),
		("dirt", SurfaceFlags.Dirt | SurfaceFlags.Foliage | SurfaceFlags.Mud | SurfaceFlags.Sand),
		("wood", SurfaceFlags.Bark | SurfaceFlags.Wood),
		("glass", SurfaceFlags.Glass),
		("water", SurfaceFlags.Water),
		("grass", SurfaceFlags.Grass)
	];

	internal static IEnumerable<string> Names => Surfaces.Select( surface => surface.Name );

	internal static byte GetSlot( SurfaceFlags flags )
	{
		for ( byte slot = 1; slot < Surfaces.Length; slot++ )
		{
			if ( (flags & Surfaces[slot].Flags) != 0 )
			{
				return slot;
			}
		}

		return 0;
	}

	// Some props only have a material or model name. Prefer explicit flags
	// whenever available, even when the surface type is unfamiliar.
	static readonly (SurfaceFlags Surface, string[] Keywords)[] NameHints =
	[
		(SurfaceFlags.Glass, ["glass"]),
		(SurfaceFlags.Wood, ["wood", "plank"]),
		(SurfaceFlags.Dirt, ["sand", "dirt"]),
		(SurfaceFlags.Metal, ["metal", "truck", "vehicle_", "barrel", "pipe", "fence", "wire", "tank", "steel"])
	];

	internal static byte FromName( string name )
	{
		foreach ( var (surface, keywords) in NameHints )
		{
			foreach ( var keyword in keywords )
			{
				if ( name.Contains( keyword ) )
				{
					return GetSlot( surface );
				}
			}
		}

		return 0;
	}
}

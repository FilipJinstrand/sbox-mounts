namespace IW4;

internal sealed partial class Zone
{
	internal record Diffuse( string Image, int TintOffset );
	internal record WorldMaterial( int NameOffset, Diffuse Color );

	internal long MaterialOrigin( World map )
	{
		long first = long.MaxValue;
		for ( int i = 0; i < ReadInt32( map.Header + 16 ); i++ )
		{
			long slot = ReadInt64( map.SurfaceOffset + i * 32 + 16 );
			if ( slot is >= 0x30000001 and < 0x40000000 )
			{
				first = Math.Min( first, slot );
			}
		}
		return first;
	}

	internal IEnumerable<WorldMaterial> WorldMaterials( World map, Dictionary<long, string> images )
	{
		int count = ReadInt32( map.Header + 388 );
		long origin = MaterialOrigin( map );
		if ( count is < 1 or > 65536 || origin == long.MaxValue )
		{
			yield break;
		}

		long address = origin - 1 + count * 16;
		int start = map.IndexOffset + ReadInt32( map.Header + 240 ) * 2;
		for ( int i = start; i < map.SurfaceOffset - 8; i++ )
		{
			if ( Data[i] != 'w' || Data[i + 1] != 'c' || Data[i + 2] != '/' || ReadInt64( i - 120 ) != -1 || ReadString( i ).Length < 3 )
			{
				continue;
			}
			yield return new( i, ReadDiffuse( i, map.SurfaceOffset, images, ref address ) );
		}
	}

	// File offsets include inline image headers and load data. Shared references
	// use one-based offsets into block 3, which only holds the aligned tables,
	// names and pointer slots. Advance the two cursors independently.
	internal Diffuse ReadDiffuse( int name, int limit, Dictionary<long, string> images, ref long address )
	{
		static long Align( long value, int alignment ) => (value + alignment - 1) & -alignment;

		int nameBytes = ReadString( name ).Length + 1;
		int table = name + nameBytes;
		int textures = Data[name - 40];
		int constants = Data[name - 39];
		int states = Data[name - 38];
		int cursor = table + textures * 16;
		long slots = Align( address + nameBytes, 4 );
		bool knownAddress = address > 0;
		long next = slots + textures * 16;
		address = 0;
		if ( cursor > limit || textures > 0 && ReadInt64( name - 24 ) != -1 )
		{
			return new( null, 0 );
		}

		string color = null;
		for ( int i = 0; i < textures; i++ )
		{
			int slot = table + i * 16;
			int semantic = Data[slot + 7];
			long image = ReadInt64( slot + 8 );
			if ( image != -1 )
			{
				if ( semantic == 2 )
				{
					color = images.GetValueOrDefault( image );
				}
				continue;
			}

			// Water stores a simulation grid before its setup image.
			if ( semantic == 11 )
			{
				if ( cursor > limit - 96 )
				{
					return new( null, 0 );
				}
				int width = ReadInt32( cursor + 32 );
				int height = ReadInt32( cursor + 36 );
				if ( width is < 1 or > 1024 || height is < 1 or > 1024 )
				{
					return new( null, 0 );
				}
				int size = 96 + width * height * 12;
				next = Align( next, 4 ) + size;
				cursor += size;
			}

			if ( cursor > limit - 40 )
			{
				return new( null, 0 );
			}
			bool inlineName = ReadInt64( cursor + 32 ) == -1;
			bool loadData = ReadInt64( cursor ) == -2;
			cursor += 40;
			if ( inlineName )
			{
				string path = ReadString( cursor );
				cursor += path.Length + 1;
				next += path.Length + 1;
				if ( semantic == 2 )
				{
					color = path.TrimStart( ',' ).ToLowerInvariant();
					if ( knownAddress )
					{
						images.TryAdd( slots + i * 16 + 9, color );
					}
				}
			}
			if ( loadData )
			{
				cursor += 16;
				next = Align( next, 8 ) + 8;
			}
		}

		if ( cursor > limit - constants * 32 - states * 8 )
		{
			return new( null, 0 );
		}

		int tint = 0;
		for ( int i = 0; i < constants; i++ )
		{
			int entry = cursor + i * 32;
			if ( ReadString( entry + 4, 12 ) == "colorTint" )
			{
				tint = entry + 16;
			}
		}
		if ( knownAddress )
		{
			address = (constants == 0 ? next : Align( next, 16 ) + constants * 32) + states * 8;
		}
		return new( color, tint );
	}
}

using System.IO.Compression;
using System.Text;

namespace IW4;

// Layout of the current 64-bit Steam IW4 fastfiles. All positions are in the
// inflated stream, never process addresses. Read only the original local files.
internal sealed partial class Zone( byte[] bytes )
{
	internal readonly byte[] Data = bytes;
	internal int ReadInt32( int p ) => BitConverter.ToInt32( Data, p );
	internal int ReadUInt16( int p ) => BitConverter.ToUInt16( Data, p );
	internal long ReadInt64( int p ) => BitConverter.ToInt64( Data, p );
	internal float ReadFloat( int p ) => BitConverter.ToSingle( Data, p );
	internal string ReadString( int p, int max = 192 )
	{
		if ( p < 0 || p >= Data.Length )
		{
			return "";
		}

		int n = Data.AsSpan( p, Math.Min( max, Data.Length - p ) ).IndexOf( (byte)0 );
		return n <= 0 ? "" : Encoding.ASCII.GetString( Data, p, n );
	}

	static bool IsAssetName( string s ) => s.Length is > 0 and < 128 && s.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' or '/' or '$' or '.' or '+' ) && !s.Contains( ".." );
	// v276 starts with a 21-byte header and an 8 KiB table. Every group
	// of up to 256 compressed pages is preceded by its own 8 KiB table.
	const int HeaderSize = 21;
	const int PageSize = 8192;
	const int GroupSize = 256 * PageSize;
	const int MaxFileSize = 256 * 1024 * 1024;
	const int MaxZoneSize = 512 * 1024 * 1024;

	internal static Zone Open( Stream file )
	{
		using ( file )
		{
			Span<byte> h = stackalloc byte[HeaderSize];
			file.ReadExactly( h );
			if ( !h[..8].SequenceEqual( "IWff0100"u8 ) || BitConverter.ToInt32( h[8..] ) != 276 ||
				file.Length > MaxFileSize || file.Length <= HeaderSize + 2 * PageSize )
			{
				throw new InvalidDataException( "Expected 64-bit IW4 Steam zone v276" );
			}

			var zipped = new byte[(int)file.Length];
			int n = 0;
			file.Position = HeaderSize + PageSize;
			while ( file.Position + PageSize < file.Length )
			{
				file.Position += PageSize;
				int count = (int)Math.Min( GroupSize, file.Length - file.Position );
				file.ReadExactly( zipped.AsSpan( n, count ) );
				n += count;
			}
			// IW4 wraps the deflate payload in a two-byte zlib header. The
			// installed zones use a 32 KiB window and no preset dictionary.
			if ( n < 6 || zipped[0] != 0x78 || (zipped[1] & 0x20) != 0 || (zipped[0] * 256 + zipped[1]) % 31 != 0 )
			{
				throw new InvalidDataException( "Unsupported zone compression header" );
			}

			using var compressed = new MemoryStream( zipped, 2, n - 2 );
			using var z = new DeflateStream( compressed, CompressionMode.Decompress );
			z.ReadExactly( h );
			int length = BitConverter.ToInt32( h ) + 40;
			if ( length < 72 || length > MaxZoneSize )
			{
				throw new InvalidDataException( "Invalid zone size" );
			}

			var b = new byte[length];
			h.CopyTo( b );
			z.ReadExactly( b.AsSpan( h.Length ) );
			return new Zone( b );
		}
	}

	string[] _strings;
	internal string Bone( int id )
	{
		if ( _strings == null )
		{
			int count = ReadInt32( 40 );
			if ( count < 1 || count > 65536 || count > (Data.Length - 72) / 8 )
			{
				throw new InvalidDataException();
			}

			var arr = new string[count];
			int p = 72 + 8 * count;
			for ( int i = 0; i < count; i++ )
			{
				if ( ReadInt64( 72 + 8 * i ) == 0 )
				{
					arr[i] = "";
					continue;
				}
				arr[i] = ReadString( p, 4096 );
				p += arr[i].Length + 1;
			}
			_strings = arr;
		}
		return id < _strings.Length && _strings[id].Length > 0 ? _strings[id] : "bone_" + id;
	}

	internal record Part( int Header, int Vertex, int Blend, int List, int Index );
	internal record Prop( string Name, int At, int SurfaceOffset, bool SharedName = false )
	{
		internal int BoneStart => At + 408 + (SharedName ? 0 : Name.Length + 1);
	}

	internal record Motion( string Name, int At );
	internal record World( int Header, int VertexOffset, int IndexOffset, int SurfaceOffset, int Instances, int End );
	internal record Catalog( string Name, World Map, List<Prop> Models, List<Motion> Anims );

	readonly Dictionary<int, List<Part>> _parsed = new();
	readonly Dictionary<int, (int At, int Count)> _vertices = new(), _indices = new();
	int _vertexAddress = 0x60000001, _indexAddress = 0x70000001;
	internal List<Part> Parts( int at )
	{
		if ( _parsed.TryGetValue( at, out var cached ) )
		{
			return cached;
		}

		int n = ReadUInt16( at + 16 );
		if ( n < 1 || n > 128 )
		{
			throw new InvalidDataException();
		}

		int h = at + 49 + ReadString( at + 48 ).Length, p = h + 88 * n;
		var list = new List<Part>( n );
		for ( int i = 0; i < n; i++, h += 88 )
		{
			int vc = ReadUInt16( h + 2 );
			int tc = ReadUInt16( h + 4 );
			int rigid = ReadInt32( h + 48 );
			if ( vc == 0 || tc == 0 || rigid < 0 || rigid > 256 || ReadInt64( h + 40 ) == 0 || ReadInt64( h + 16 ) == 0 )
			{
				throw new InvalidDataException();
			}

			int blend = p;
			if ( ReadInt64( h + 32 ) == -1 )
			{
				p += 2 * (ReadUInt16( h + 24 ) + 3 * ReadUInt16( h + 26 ) + 5 * ReadUInt16( h + 28 ) + 7 * ReadUInt16( h + 30 ));
			}

			int vert = 0;
			if ( ReadInt64( h + 40 ) == -1 )
			{
				vert = p;
				p += vc * 32;
				if ( Math.Abs( ReadFloat( vert + 12 ) ) != 1 || Math.Abs( ReadFloat( p - 20 ) ) != 1 )
				{
					throw new InvalidDataException();
				}
			}

			int vl = ReadInt64( h + 56 ) == -1 ? p : 0;
			if ( vl != 0 )
			{
				p += rigid * 16;
			}

			for ( int j = 0; vl != 0 && j < rigid; j++ )
			{
				if ( ReadInt64( vl + j * 16 + 8 ) == -1 )
				{
					int nodes = ReadInt32( p + 24 ), leaves = ReadInt32( p + 40 );
					if ( (uint)nodes > 1000000 || (uint)leaves > 1000000 )
					{
						throw new InvalidDataException();
					}

					if ( 56 + 16 * nodes + 2 * leaves > Data.Length - p )
					{
						throw new InvalidDataException( "Truncated surface tree" );
					}

					p += 56 + 16 * nodes + 2 * leaves;
				}
			}
			int idx = 0;
			if ( ReadInt64( h + 16 ) == -1 )
			{
				idx = p;
				p += tc * 6;
			}

			if ( (uint)p > Data.Length )
			{
				throw new InvalidDataException();
			}

			list.Add( new( h, vert, blend, vl, idx ) );
		}
		foreach ( var part in list )
		{
			if ( ReadInt64( part.Header + 40 ) == -1 )
			{
				int count = ReadUInt16( part.Header + 2 );
				_vertices[_vertexAddress] = (part.Vertex, count);
				_vertexAddress += count * 32;
			}
			if ( ReadInt64( part.Header + 16 ) == -1 )
			{
				int count = ReadUInt16( part.Header + 4 );
				_indices[_indexAddress] = (part.Index, count);
				_indexAddress += (count * 6 + 15) & ~15;
			}
		}

		// A rear wheel can reference the front wheel's index buffer in this
		// same table. Resolve references only after registering every inline
		// buffer. A failed scan must not advance either block cursor.
		var resolved = new List<Part>( n );
		foreach ( var part in list )
		{
			int header = part.Header;
			int vertex = part.Vertex;
			int index = part.Index;
			int vertices = ReadUInt16( header + 2 );
			int triangles = ReadUInt16( header + 4 );
			if ( vertex == 0 && _vertices.TryGetValue( ReadInt32( header + 40 ), out var v ) && v.Count == vertices )
			{
				vertex = v.At;
			}
			if ( index == 0 && _indices.TryGetValue( ReadInt32( header + 16 ), out var ix ) && ix.Count == triangles )
			{
				index = ix.At;
			}
			if ( vertex != 0 && index != 0 && ReadUInt16( index ) < vertices )
			{
				resolved.Add( part with { Vertex = vertex, Index = index } );
			}
		}

		return _parsed[at] = resolved;
	}

	int FindSurface( int m, int limit )
	{
		if ( ReadInt64( m + 104 ) != -2 )
		{
			return 0;
		}

		int n = ReadUInt16( m + 100 );
		foreach ( var pair in _parsed )
		{
			if ( pair.Key > m + 408 && pair.Key < limit && ReadInt32( pair.Key + 16 ) == n && pair.Value.Count > 0 )
			{
				return pair.Key;
			}
		}
		return 0;
	}

	internal static bool IsInvalidRecord( Exception ex ) =>
		ex is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException;

	// Shared XModel names point into the numbered config strings in block 3.
	// The stream and block offsets differ by the padding of the preceding tables.
	int _nameBias;

	string SharedModelName( int address )
	{
		int offset = address - 0x30000000;
		if ( offset < 1 || offset > Data.Length - 128 )
		{
			return "";
		}

		if ( _nameBias == 0 )
		{
			for ( int bias = 80; bias <= 104; bias++ )
			{
				int start = offset + bias;
				if ( Data[start - 6] != 0 || Data[start - 1] != 0 || !int.TryParse( ReadString( start - 5, 5 ), out var id ) || id < 1000 )
				{
					continue;
				}

				if ( IsAssetName( ReadString( start ) ) && char.IsAsciiLetter( (char)Data[start] ) )
				{
					_nameBias = bias;
					break;
				}
			}
		}

		return _nameBias == 0 ? "" : ReadString( offset + _nameBias ).ToLowerInvariant();
	}

	// Model variants can reuse an earlier LOD while carrying their own material table.
	// Require a unique match for the skeleton size, surface count and exact model bounds.
	int SharedSurface( List<Prop> models, int index )
	{
		int offset = models[index].At;
		int match = 0;
		for ( int i = 0; i < index; i++ )
		{
			var other = models[i];
			if ( other.SurfaceOffset == 0 || ReadUInt16( offset + 8 ) != ReadUInt16( other.At + 8 )
				|| ReadUInt16( offset + 100 ) != ReadUInt16( other.At + 100 )
				|| !Data.AsSpan( offset + 352, 28 ).SequenceEqual( Data.AsSpan( other.At + 352, 28 ) ) )
			{
				continue;
			}

			if ( match != 0 && match != other.SurfaceOffset )
			{
				return 0;
			}
			match = other.SurfaceOffset;
		}
		return match;
	}

	// Locate candidate records in the inflated stream. The v276 layout embeds
	// inline names after the record, with -1 and -2 denoting inline data.
	// Keep offsets only, so catalogs can outlive the inflated byte array.
	internal Catalog Scan( string name )
	{
		var models = new List<Prop>();
		var anim = new List<Motion>();
		int last = Data.Length - 420;
		for ( int p = 0; p < last; p++ )
		{
			bool sharedName = Data[p + 3] is >= 0x30 and < 0x40 && ReadInt64( p ) is >= 0x30000001 and < 0x40000000;
			if ( !sharedName && (Data[p] != 255 || ReadInt64( p ) != -1) )
			{
				continue;
			}

			// A referenced asset still consumes a draw slot even when it has no local data.
			if ( !sharedName && Data[p + 408] == ',' && ReadInt64( p + 8 ) == 0 && IsAssetName( ReadString( p + 409 ) ) )
			{
				models.Add( new( ReadString( p + 409 ).ToLowerInvariant(), p, 0 ) );
				p += 407;
				continue;
			}

			if ( !sharedName && ReadInt64( p + 8 ) == -1 && ReadInt32( p + 16 ) is > 0 and < 129 && Data[p + 48] > 32 && IsAssetName( ReadString( p + 48 ).Replace( ' ', '_' ) ) )
			{
				// The scan also hits unrelated records with a matching prefix.
				// Only complete surface tables are cached by Parts.
				try
				{
					Parts( p );
				}
				catch ( Exception ex ) when ( IsInvalidRecord( ex ) )
				{
					continue;
				}
			}
			if ( ReadInt32( p + 12 ) == 0x3f800000 && Data[p + 8] > 0 && Data[p + 9] <= Data[p + 8] && Data[p + 10] > 0 &&
			   ReadUInt16( p + 100 ) > 0 && ReadUInt16( p + 100 ) <= Data[p + 10] && ReadUInt16( p + 102 ) == 0 && ReadInt64( p + 104 ) != 0 )
			{
				string modelName = sharedName ? SharedModelName( ReadInt32( p ) ) : ReadString( p + 408 ).ToLowerInvariant();
				// Later block references can name a model outside the config strings.
				// Keep its slot so subsequent placements still line up with their models.
				if ( sharedName && !IsAssetName( modelName ) && ReadInt64( p + 88 ) == -1 && ReadInt64( p + 104 ) == -2 )
				{
					modelName = $"shared_{ReadInt32( p ):x}";
				}
				if ( IsAssetName( modelName ) )
				{
					models.Add( new( modelName, p, 0, sharedName ) );
					p += 407;
					continue;
				}
			}
			if ( sharedName )
			{
				continue;
			}
			if ( Data[p + 20] > 7 || Data[p + 30] == 0 || Data[p + 32] > 3 || ReadInt64( p + 56 ) != -1 || ReadFloat( p + 44 ) is not (> 0 and < 501) ||
			   Data[p + 21] + Data[p + 22] + Data[p + 23] + Data[p + 24] + Data[p + 25] != Data[p + 30] ||
			   Data[p + 26] + Data[p + 27] + Data[p + 28] + Data[p + 29] != Data[p + 30] )
			{
				continue;
			}

			bool valid = true;
			for ( int j = 64; j < 136; j += 8 )
			{
				if ( ReadInt64( p + j ) is not (0 or -1) )
				{
					valid = false;
					break;
				}
			}
			if ( valid && IsAssetName( ReadString( p + 136 ) ) )
			{
				anim.Add( new( ReadString( p + 136 ).ToLowerInvariant(), p ) );
				p += 135;
			}
		}
		for ( int i = 0; i < models.Count; i++ )
		{
			models[i] = models[i] with
			{
				SurfaceOffset = ReadInt64( models[i].At + 104 ) > 0
					? SharedSurface( models, i )
					: FindSurface( models[i].At, i + 1 < models.Count ? models[i + 1].At : Data.Length )
			};
		}

		return new( name, name.StartsWith( "mp_" ) ? FindMap( name ) : null, models, anim );
	}

	World FindMap( string name )
	{
		var match = Encoding.ASCII.GetBytes( name + "\0" );
		int cursor = 936;
		while ( cursor < Data.Length )
		{
			int offset = Data.AsSpan( cursor ).IndexOf( match );
			if ( offset < 0 )
			{
				return null;
			}

			int header = cursor + offset - 936;
			cursor += offset + 1;
			if ( ReadInt64( header ) != -1 || ReadInt64( header + 200 ) != -1 || ReadInt64( header + 248 ) != -1 )
			{
				continue;
			}

			int vertexCount = ReadInt32( header + 192 );
			int indexCount = ReadInt32( header + 240 );
			int surfaceCount = ReadInt32( header + 16 );
			int propCount = ReadInt32( header + 664 );
			if ( vertexCount is < 10 or > 5000000 || indexCount is < 3 or > 24000000 || surfaceCount is < 10 or > 100000 || propCount is < 0 or > 100000 )
			{
				continue;
			}

			int vertices = header + 936;
			for ( ; vertices < Data.Length - 44 * vertexCount - 2 * indexCount; vertices++ )
			{
				if ( Data[vertices + 14] != 128 ||
					Math.Abs( ReadFloat( vertices + 12 ) ) != 1 ||
					Math.Abs( ReadFloat( vertices + 56 ) ) != 1 ||
					Math.Abs( ReadFloat( vertices + 100 ) ) != 1 ||
				   Math.Abs( ReadFloat( vertices + 144 ) ) != 1 ||
					Math.Abs( ReadFloat( vertices + 44 * vertexCount - 32 ) ) != 1 )
				{
					continue;
				}

				int layerBytes = ReadInt32( header + 216 );
				if ( layerBytes < 0 || layerBytes > Data.Length - vertices - vertexCount * 44 - indexCount * 2 )
				{
					continue;
				}

				int indices = vertices + vertexCount * 44 + layerBytes;
				int max = Data.Length - surfaceCount * 56 - propCount * 88;
				for ( int surfaces = indices + indexCount * 2; surfaces < max; surfaces++ )
				{
					if ( Data[surfaces + 19] is < 0x30 or > 0x3f ||
						ReadInt32( surfaces + 20 ) != 0 ||
						ReadInt32( surfaces + 12 ) != 0 || ReadUInt16( surfaces + 10 ) == 0 ||
					   ReadInt32( surfaces + 44 ) != ReadUInt16( surfaces + 10 ) * 3 ||
						ReadInt32( surfaces + 76 ) != ReadInt32( surfaces + 44 ) + ReadUInt16( surfaces + 42 ) * 3 ||
						ReadInt32( surfaces + 108 ) != ReadInt32( surfaces + 76 ) + ReadUInt16( surfaces + 74 ) * 3 )
					{
						continue;
					}

					int validSurfaces = 0;
					for ( int i = 0; i < surfaceCount; i++ )
					{
						int surface = surfaces + i * 32;
						if ( (uint)ReadInt32( surface + 4 ) < vertexCount && (uint)ReadInt32( surface + 12 ) < indexCount && ReadUInt16( surface + 10 ) > 0 && ReadInt32( surface + 20 ) == 0 )
						{
							validSurfaces++;
						}
					}
					if ( validSurfaces < surfaceCount * 0.98 )
					{
						continue;
					}

					int instances = surfaces + surfaceCount * 56;
					return new( header, vertices, indices, surfaces, instances, instances + propCount * 88 );
				}
				return null;
			}
		}
		return null;
	}
}

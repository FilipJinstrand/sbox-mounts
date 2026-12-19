using NumericsVector = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

namespace IW4;

internal sealed partial class Zone
{
	internal sealed record Pose( string[] Names, int Frames, float Rate, Quaternion[] Quats, NumericsVector[] Positions, NumericsVector[] Travel, Quaternion[] Turn );
	// Each XAnim record groups rotations by encoding, then gives a separate
	// bone index for each translation. The two sets of keys need not line up.
	internal Pose Decode( Motion motion, bool verify = false )
	{
		int header = motion.At;
		int boneCount = Data[header + 30];
		int lastFrame = ReadUInt16( header + 18 );
		int indexSize = lastFrame < 256 ? 1 : 2;

		if ( lastFrame > 8192 || boneCount * (lastFrame + 1) > 600000 )
		{
			throw new InvalidDataException( "Animation bounds" );
		}

		int namesOffset = header + 137 + motion.Name.Length;
		int cursor = namesOffset + boneCount * 2 + Data[header + 31] * 8;

		// Multiplayer running deaths keep horizontal travel and yaw in
		// XAnimDeltaPart, outside the local skeleton tracks.
		bool hasRootMotion = !verify && motion.Name.StartsWith( "pb_death_run_" );
		var travel = hasRootMotion ? new NumericsVector[lastFrame + 1] : null;
		var turn = hasRootMotion ? new Quaternion[lastFrame + 1] : null;
		if ( hasRootMotion )
		{
			Array.Fill( turn, Quaternion.Identity );
		}

		if ( ReadInt64( header + 128 ) != 0 )
		{
			int delta = cursor;
			cursor += 24;
			for ( int j = 0; j < 3; j++ )
			{
				if ( ReadInt64( delta + j * 8 ) == 0 )
				{
					continue;
				}

				int size = ReadUInt16( cursor );
				if ( hasRootMotion && size > 0 && j < 2 )
				{
					if ( size > lastFrame )
					{
						throw new InvalidDataException( "Death delta count" );
					}

					int times = cursor + (j == 0 ? 40 : 16);
					int values = times + (size + 1) * indexSize;
					NumericsVector Read( int at ) => new( ReadFloat( at ), ReadFloat( at + 4 ), ReadFloat( at + 8 ) );
					int previousTime = 0;
					for ( int k = 0; k <= size; k++ )
					{
						int time = indexSize == 1 ? Data[times + k] : ReadUInt16( times + k * 2 );
						if ( time < previousTime || time > lastFrame )
						{
							throw new InvalidDataException( "Death delta time" );
						}

						if ( j == 0 )
						{
							int stride = Data[cursor + 2] == 0 ? 2 : 1, at = values + 3 * k * stride;
							float Coord( int axis ) => stride == 1 ? Data[at + axis] : ReadUInt16( at + 2 * axis );
							var value = Read( cursor + 8 ) + Read( cursor + 20 ) * new NumericsVector( Coord( 0 ), Coord( 1 ), Coord( 2 ) );
							if ( !float.IsFinite( value.LengthSquared() ) || value.Length() > 1024 )
							{
								throw new InvalidDataException( "Death displacement" );
							}

							for ( int frame = previousTime; frame <= time; frame++ )
							{
								travel[frame] = time == previousTime ? value : NumericsVector.Lerp( travel[previousTime], value, (float)(frame - previousTime) / (time - previousTime) );
							}
						}
						else
						{
							int at = values + 4 * k;
							var value = new Quaternion( 0, 0, (short)ReadUInt16( at ), (short)ReadUInt16( at + 2 ) );
							value = value.LengthSquared() > 0 ? Quaternion.Normalize( value ) : Quaternion.Identity;
							for ( int frame = previousTime; frame <= time; frame++ )
							{
								turn[frame] = time == previousTime ? value : Quaternion.Slerp( turn[previousTime], value, (float)(frame - previousTime) / (time - previousTime) );
							}
						}
						previousTime = time;
					}
				}
				if ( size == 0 )
				{
					cursor += j == 0 ? 20 : j == 1 ? 12 : 16;
				}
				else
				{
					cursor += (j == 0 ? 40 : 16) + (size + 1) * (indexSize + (j == 0 ? (Data[cursor + 2] != 0 ? 3 : 6) : j == 1 ? 4 : 8));
				}
			}
		}

		// Adjacent streams share the same record. Check each advance before
		// converting counts into byte offsets, including the 32-bit counts.
		int Advance( int offset, int count, int stride )
		{
			if ( offset < 0 || offset > Data.Length || count < 0 || count > (Data.Length - offset) / stride )
			{
				throw new InvalidDataException( "Animation streams exceed zone length" );
			}

			return offset + count * stride;
		}

		int byteCursor = cursor;
		int byteEnd = Advance( byteCursor, ReadUInt16( header + 8 ), 1 );
		int shortCursor = byteEnd;
		int shortEnd = Advance( shortCursor, ReadUInt16( header + 10 ), 2 );
		int floatCursor = shortEnd;
		int floatEnd = Advance( floatCursor, ReadUInt16( header + 12 ), 4 );
		int randomShort = floatEnd;
		int randomShortEnd = Advance( randomShort, ReadInt32( header + 36 ), 2 );
		int randomByte = randomShortEnd;
		int randomByteEnd = Advance( randomByte, ReadUInt16( header + 14 ), 1 );
		int indexCursor = Advance( randomByteEnd, ReadUInt16( header + 16 ), 4 );
		int indexEnd = Advance( indexCursor, ReadInt32( header + 40 ), indexSize );

		int[] keys = new int[lastFrame + 1];
		var names = new string[boneCount];
		for ( int i = 0; i < boneCount; i++ )
		{
			names[i] = Bone( ReadUInt16( namesOffset + i * 2 ) );
		}

		var rotations = new Quaternion[verify ? 0 : boneCount * (lastFrame + 1)];
		var translations = new NumericsVector[rotations.Length];
		Array.Fill( rotations, Quaternion.Identity );
		int NextShort()
		{
			shortCursor += 2;
			return ReadUInt16( shortCursor - 2 );
		}
		float ReadComponent( ref int at )
		{
			at += 2;
			return (short)ReadUInt16( at - 2 ) / 32767f;
		}
		Quaternion ReadRotation( ref int at, bool half )
		{
			float x = half ? 0 : ReadComponent( ref at );
			float y = half ? 0 : ReadComponent( ref at );
			float z = ReadComponent( ref at );
			float w = ReadComponent( ref at );
			Quaternion q = new( x, y, z, w );
			return q.LengthSquared() < 0.00001f ? Quaternion.Identity : Quaternion.Normalize( q );
		}
		int ReadKeyTimes()
		{
			int count = NextShort() + 1;
			if ( count > lastFrame + 1 )
			{
				throw new InvalidDataException( "Key count" );
			}

			if ( indexSize == 2 && count >= 65 )
			{
				shortCursor += 2 * ((count - 2) / 256 + 2);
			}

			for ( int i = 0; i < count; i++ )
			{
				if ( indexSize == 1 )
				{
					keys[i] = Data[byteCursor++];
				}
				else if ( count <= 64 )
				{
					keys[i] = NextShort();
				}
				else
				{
					keys[i] = ReadUInt16( indexCursor );
					indexCursor += 2;
				}
				if ( keys[i] > lastFrame || i > 0 && keys[i] < keys[i - 1] )
				{
					throw new InvalidDataException( "Key time" );
				}
			}
			return count;
		}
		NumericsVector ReadVector()
		{
			floatCursor += 12;
			return new( ReadFloat( floatCursor - 12 ), ReadFloat( floatCursor - 8 ), ReadFloat( floatCursor - 4 ) );
		}
		int NextUnsignedShort()
		{
			randomShort += 2;
			return ReadUInt16( randomShort - 2 );
		}
		int bone = Data[header + 21];
		for ( int kind = 1; kind <= 4; kind++ )
		{
			for ( int j = 0; j < Data[header + 21 + kind]; j++, bone++ )
			{
				int count = kind < 3 ? ReadKeyTimes() : 1, previousTime = 0;
				Quaternion a = Quaternion.Identity;
				for ( int k = 0; k < count; k++ )
				{
					int time = count == 1 ? lastFrame : keys[k];
					Quaternion q = kind < 3 ? ReadRotation( ref randomShort, kind == 1 ) : ReadRotation( ref shortCursor, kind == 3 );
					if ( !verify )
					{
						for ( int frame = previousTime; frame <= time; frame++ )
						{
							rotations[frame * boneCount + bone] = k == 0 || time == previousTime ? q : Quaternion.Slerp( a, q, (float)(frame - previousTime) / (time - previousTime) );
						}
					}
					previousTime = time;
					a = q;
				}
			}
		}
		for ( int kind = 5; kind <= 8; kind++ )
		{
			for ( int j = 0; j < Data[header + 21 + kind]; j++ )
			{
				bone = Data[byteCursor++];
				if ( bone >= boneCount )
				{
					throw new InvalidDataException( "Bone index" );
				}

				if ( kind == 8 )
				{
					continue;
				}

				int count = kind == 7 ? 1 : ReadKeyTimes(), previousTime = 0;
				NumericsVector min = ReadVector();
				NumericsVector scale = kind == 7 ? NumericsVector.Zero : ReadVector();
				NumericsVector a = NumericsVector.Zero;
				for ( int k = 0; k < count; k++ )
				{
					int time = count == 1 ? lastFrame : keys[k];
					NumericsVector v = kind switch
					{
						5 => new NumericsVector( Data[randomByte++], Data[randomByte++], Data[randomByte++] ),
						6 => new NumericsVector( NextUnsignedShort(), NextUnsignedShort(), NextUnsignedShort() ),
						_ => NumericsVector.Zero
					};
					NumericsVector x = min + scale * v;
					if ( !float.IsFinite( x.LengthSquared() ) || x.LengthSquared() > 1e10f )
					{
						throw new InvalidDataException( "Translation" );
					}

					if ( !verify )
					{
						for ( int frame = previousTime; frame <= time; frame++ )
						{
							translations[frame * boneCount + bone] = k == 0 || time == previousTime ? x : NumericsVector.Lerp( a, x, (float)(frame - previousTime) / (time - previousTime) );
						}
					}
					previousTime = time;
					a = x;
				}
			}
		}
		if ( shortCursor != shortEnd || byteCursor != byteEnd || floatCursor != floatEnd || randomShort != randomShortEnd || randomByte != randomByteEnd || indexCursor != indexEnd )
		{
			throw new InvalidDataException( "Stream lengths" );
		}

		return new( names, lastFrame + 1, ReadFloat( header + 44 ), rotations, translations, travel, turn );
	}
}

using System.Buffers.Binary;

namespace IW4;

public sealed partial class MW2Mount
{
	readonly record struct SoundRecord( string Name, int Offset );

	// Keep only offsets into the local zone. Avoid scanning the entire file
	// when stepping onto a different surface for the first time.
	static List<SoundRecord> IndexSounds( Zone zone )
	{
		var sounds = new List<SoundRecord>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var data = zone.Data.AsSpan();
		int cursor = 64;
		while ( cursor < data.Length )
		{
			int match = data[cursor..].IndexOf( ".wav\0"u8 );
			if ( match < 0 )
			{
				break;
			}

			cursor += match + 5;
			int i = cursor - 5;
			while ( i > 64 && cursor - i < 160 && data[i - 1] is >= 32 and <= 126 )
			{
				i--;
			}

			if ( zone.ReadInt64( i - 64 ) != -1 || zone.ReadUInt16( i - 56 ) != 1 || zone.ReadUInt16( i - 42 ) != 16 || zone.ReadInt64( i - 8 ) != -2 )
			{
				continue;
			}

			string name = zone.ReadString( i );
			if ( !HasPlayableSamples( zone, i, name ) )
			{
				continue;
			}

			if ( name.StartsWith( '/' ) || name.Contains( ".." ) || name.Contains( '\\' ) || name.Contains( ':' ) || !seen.Add( name ) )
			{
				continue;
			}

			sounds.Add( new SoundRecord( name, i ) );
		}
		return sounds;
	}

	int RegisterSounds( MountContext context, string zone, List<SoundRecord> sounds, HashSet<string> paths )
	{
		// Global player sounds retain their existing paths. A map may have
		// a different recording under the same name, so keep its zone prefix.
		string prefix = zone == "localized_common_mp" ? "sound/" : $"sound/{zone}/";
		var shots = Weapons.Select( weapon => $"weapons/{weapon.Shot}.wav" ).ToHashSet();
		int count = 0;
		foreach ( var sound in sounds )
		{
			string path = prefix + sound.Name;
			if ( !paths.Add( path ) )
			{
				continue;
			}

			bool loop = sound.Name.Contains( "_loop_" ) || sound.Name.EndsWith( "_loop.wav" );
			context.Add( ResourceType.Sound, path, new ZoneSound( this, zone, sound.Name, sound.Offset, loop ) );
			count++;

			if ( zone == "localized_common_mp" && shots.Contains( sound.Name ) )
			{
				var shot = new ZoneSound( this, zone, sound.Name, sound.Offset, shot: true ) { Flags = ResourceFlags.DeveloperOnly };
				context.Add( ResourceType.Sound, $"shots/{sound.Name}", shot );
			}
		}
		return count;
	}

	static bool HasPlayableSamples( Zone zone, int offset, string name )
	{
		int size = zone.ReadInt32( offset - 32 );
		int channels = zone.ReadUInt16( offset - 54 );
		int rate = zone.ReadInt32( offset - 52 );
		return channels is 1 or 2 && rate is >= 8000 and <= 96000 && size is >= 2 and <= 4000000 &&
			size % (channels * 2) == 0 && size <= zone.Data.Length - offset - name.Length - 1;
	}

	sealed class ZoneSound( MW2Mount owner, string zone, string name, int offset, bool loop = false, bool shot = false ) : ResourceLoader<MW2Mount>
	{
		protected override object Load()
		{
			var z = owner.GetZone( zone );
			int i = offset;
			if ( i < 64 || i >= z.Data.Length || z.ReadString( i ) != name || z.ReadInt64( i - 64 ) != -1 || z.ReadUInt16( i - 56 ) != 1 || z.ReadUInt16( i - 42 ) != 16 || z.ReadInt64( i - 8 ) != -2 )
			{
				throw new InvalidDataException( name );
			}

			int size = z.ReadInt32( i - 32 );
			int channels = z.ReadUInt16( i - 54 );
			uint rate = (uint)z.ReadInt32( i - 52 );
			if ( !HasPlayableSamples( z, i, name ) )
			{
				throw new InvalidDataException( name );
			}

			var samples = z.Data.AsSpan( i + name.Length + 1, size );
			if ( shot )
			{
				samples = FadeShot( samples, (int)rate, channels );
			}

			return SoundFile.FromPcm( Path, samples, new SoundFile.PcmOptions { Rate = rate, Channels = channels, Bits = 16, Loop = loop } );
		}

		// Player recordings already contain several seconds of outdoor echo.
		// Keep the initial crack, then fade the stereo pair together. Never
		// modify the zone buffer shared with the full-length browser sound.
		static byte[] FadeShot( ReadOnlySpan<byte> source, int rate, int channels )
		{
			int frames = Math.Min( source.Length / (channels * 2), rate * 3 / 5 );
			byte[] copy = source[..(frames * channels * 2)].ToArray();
			int attack = rate * 8 / 100;
			for ( int i = attack; i < frames; i++ )
			{
				float fade = (frames - 1 - i) / (float)(frames - attack);
				float gain = fade * fade * fade * fade;
				for ( int channel = 0; channel < channels; channel++ )
				{
					var sample = copy.AsSpan( (i * channels + channel) * 2, 2 );
					BinaryPrimitives.WriteInt16LittleEndian( sample, (short)(BinaryPrimitives.ReadInt16LittleEndian( sample ) * gain) );
				}
			}
			return copy;
		}
	}
}

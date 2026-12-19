using System.IO.Compression;

namespace IW4;

public sealed partial class MW2Mount
{
	// One seekable stream per archive. ZipArchive shares its cursor between entries.
	private sealed class Archive : IDisposable
	{
		internal readonly ZipArchive Zip;
		public Archive( Stream source )
		{
			try
			{
				if ( !source.CanSeek )
				{
					throw new IOException( "Seekable IWD stream required" );
				}

				Zip = new ZipArchive( source, ZipArchiveMode.Read, false );
			}
			catch
			{
				source.Dispose();
				throw;
			}
		}

		public void Dispose()
		{
			lock ( this )
			{
				Zip.Dispose();
			}
		}
	}

	private sealed class Entry( Archive archive, ZipArchiveEntry entry )
	{
		public bool IsAmbience => entry.FullName.StartsWith( "sound/ambient/", StringComparison.OrdinalIgnoreCase );

		private void Read( Span<byte> destination )
		{
			lock ( archive )
			{
				using var input = entry.Open();
				input.ReadExactly( destination );
			}
		}

		public bool SupportedImage()
		{
			try
			{
				Span<byte> header = stackalloc byte[32];
				Read( header );
				return header[..4].SequenceEqual( "IWi\x08"u8 ) && header[8] is (>= 1 and <= 5) or (>= 11 and <= 13)
					&& BitConverter.ToUInt16( header[14..] ) == 1;
			}
			catch ( IOException )
			{
				return false;
			}
			catch ( InvalidDataException )
			{
				return false;
			}
		}

		public byte[] Bytes()
		{
			var bytes = new byte[checked((int)entry.Length)];
			Read( bytes );
			return bytes;
		}
	}

	private sealed class Audio( Entry entry, bool mp3 ) : ResourceLoader<MW2Mount>
	{
		protected override object Load()
		{
			var bytes = entry.Bytes();
			var options = new SoundFile.LoadOptions { Loop = entry.IsAmbience };
			return mp3 ? SoundFile.FromMp3( Path, bytes, options ) : SoundFile.FromWav( Path, bytes, options );
		}
	}

	private sealed class Surface( Image image ) : ResourceLoader<MW2Mount>
	{
		protected override async Task<object> LoadAsync()
		{
			if ( await image.GetOrCreate() is not Texture texture )
			{
				return null;
			}

			var material = BaseMaterial( Path );
			material.Set( "g_tColor", texture );
			return material;
		}
	}
}

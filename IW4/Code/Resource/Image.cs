namespace IW4;

public sealed partial class MW2Mount
{
	// FontDef records in the localized zone index the shared PC atlas.
	// Expose spacing and UVs alongside the mounted image, without exporting it.
	private sealed class HudFont : Image, IEnumerable<(string, int, Vector4, Vector4)>
	{
		readonly List<(string, int, Vector4, Vector4)> _glyphs = new();
		public HudFont( Entry entry, BaseFileSystem files ) : base( entry )
		{
			const string zone = ZonePath + "localized_code_post_gfx_mp.ff";
			if ( !files.FileExists( zone ) )
			{
				return;
			}

			try
			{
				var z = Zone.Open( files.OpenRead( zone ) );
				foreach ( var name in new[] { "hudBigFont", "hudSmallFont", "boldFont" } )
				{
					var key = System.Text.Encoding.ASCII.GetBytes( "fonts/" + name + "\0" );
					int at = z.Data.AsSpan().IndexOf( key );
					if ( at < 40 || z.ReadInt64( at - 40 ) != -1 || z.ReadInt64( at - 8 ) != -1 )
					{
						continue;
					}

					int count = z.ReadInt32( at - 28 ), start = at + key.Length;
					if ( count < 1 || count > 4096 || start + 24 * count > z.Data.Length )
					{
						continue;
					}

					for ( int i = 0; i < count; i++ )
					{
						int g = start + 24 * i, code = z.ReadUInt16( g );
						if ( code < 32 || code > 126 )
						{
							continue;
						}

						var metrics = new Vector4( (sbyte)z.Data[g + 2], (sbyte)z.Data[g + 3], z.Data[g + 4], z.ReadInt32( at - 32 ) );
						_glyphs.Add( (name, code, metrics, new Vector4( z.ReadFloat( g + 8 ), z.ReadFloat( g + 12 ), z.ReadFloat( g + 16 ), z.ReadFloat( g + 20 ) )) );
					}
				}
			}
			catch ( Exception ex ) when ( ex is IOException or InvalidDataException )
			{
				_glyphs.Clear();
			}
		}

		public IEnumerator<(string, int, Vector4, Vector4)> GetEnumerator() => _glyphs.GetEnumerator();
		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

		protected override void Shutdown()
		{
			_glyphs.Clear();
		}

	}

	private class Image( Entry entry ) : ResourceLoader<MW2Mount>
	{
		protected override object Load()
		{
			var bytes = entry.Bytes();
			int w = BitConverter.ToUInt16( bytes, 10 );
			int h = BitConverter.ToUInt16( bytes, 12 );
			if ( w < 1 || h < 1 || w > 8192 || h > 8192 )
			{
				throw new InvalidDataException( Path );
			}

			int kind = bytes[8];
			// IW4 stores the largest mip last. DXT blocks can be uploaded directly.
			if ( kind is 11 or 12 or 13 )
			{
				var fmt = kind == 11 ? ImageFormat.DXT1 : kind == 12 ? ImageFormat.DXT3 : ImageFormat.DXT5;
				int block = kind == 11 ? 8 : 16;
				var offsets = new List<int>();
				int cursor = bytes.Length;
				for ( int x = w, y = h; ; x = Math.Max( 1, x / 2 ), y = Math.Max( 1, y / 2 ) )
				{
					int size = ((x + 3) / 4) * ((y + 3) / 4) * block;
					if ( cursor - size < 32 )
					{
						break;
					}

					offsets.Add( cursor -= size );
					if ( x == 1 && y == 1 )
					{
						break;
					}
				}
				if ( offsets.Count == 0 )
				{
					throw new InvalidDataException( Path );
				}

				return Texture.Create( w, h, fmt ).WithName( Path ).WithMips( offsets.Count )
					.WithMipSource( offsets.Count, request =>
					{
						for ( int i = 0; i < request.Count; i++ )
						{
							var mip = request[i];
							int row = ((mip.Width + 3) / 4) * block;
							int src = offsets[mip.Level];
							for ( int r = 0; r < (mip.Height + 3) / 4; r++ )
							{
								bytes.AsSpan( src + r * row, row ).CopyTo( mip.Data.Slice( r * mip.RowPitch, row ) );
							}
						}
					} ).Finish();
			}
			int channels = kind switch
			{
				1 => 4,
				2 => 3,
				3 => 2,
				4 or 5 => 1,
				_ => throw new InvalidDataException( Path )
			};
			int start = bytes.Length - w * h * channels;
			if ( start < 32 )
			{
				throw new InvalidDataException( Path );
			}

			var rgba = new byte[w * h * 4];
			for ( int i = start, j = 0; i < bytes.Length; i += channels, j += 4 )
			{
				byte luma = kind == 5 ? (byte)255 : bytes[i];
				rgba[j] = channels >= 3 ? bytes[i + 2] : luma;
				rgba[j + 1] = channels >= 3 ? bytes[i + 1] : luma;
				rgba[j + 2] = luma;
				rgba[j + 3] = kind is 1 or 3 or 5 ? bytes[i + channels - 1] : (byte)255;
			}
			return Texture.Create( w, h, ImageFormat.RGBA8888 ).WithName( Path ).WithMips().WithData( rgba ).Finish();
		}
	}
}

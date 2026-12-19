namespace IW4;

public sealed partial class MW2Mount : BaseGameMount
{
	public override string Ident => "mw2";
	public override string Title => "Call of Duty: Modern Warfare 2 (2009)";
	const long MultiplayerAppId = 10190;
	public override long? SteamAppId => MultiplayerAppId;
	private BaseFileSystem _files;
	private readonly List<Archive> _archives = new();

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( MultiplayerAppId ) )
		{
			return;
		}

		_files = context.GetFileSystem( MultiplayerAppId );
		IsInstalled = _files != null && _files.FileExists( "main/iw_00.iwd" ) && _files.FileExists( ZonePath + "common_mp.ff" );
	}

	protected override Task Mount( MountContext context )
	{
		var entries = new Dictionary<string, Entry>( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in _files.FindFile( "main", "*.iwd", false ).OrderBy( x => x, StringComparer.OrdinalIgnoreCase ) )
		{
			var name = System.IO.Path.GetFileName( path );
			if ( !name.StartsWith( "iw_", StringComparison.OrdinalIgnoreCase )
				&& !name.StartsWith( "localized_", StringComparison.OrdinalIgnoreCase ) )
			{
				continue;
			}

			try
			{
				var archive = new Archive( _files.OpenRead( "main/" + name ) );
				_archives.Add( archive );
				foreach ( var item in archive.Zip.Entries )
				{
					if ( item.Length < 12 || item.Length > 128 * 1024 * 1024 )
					{
						continue;
					}

					var key = item.FullName.Replace( '\\', '/' ).ToLowerInvariant();
					if ( key.Length > 512 || key.Contains( ".." ) || key.StartsWith( '/' ) || key.Contains( ':' ) )
					{
						continue;
					}

					if ( key.EndsWith( ".iwi" ) || key.EndsWith( ".wav" ) || key.EndsWith( ".mp3" ) )
					{
						entries[key] = new Entry( archive, item );
					}
				}
			}
			catch ( Exception ex ) when ( ex is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"MW2 could not index {name}: {ex.Message}" );
			}
		}

		int sounds = 0, textures = 0, materialCount = 0, skipped = 0;
		foreach ( var (key, entry) in entries )
		{
			if ( !key.EndsWith( ".iwi" ) )
			{
				context.Add( ResourceType.Sound, key, new Audio( entry, key.EndsWith( ".mp3" ) ) );
				++sounds;
				continue;
			}
			if ( !entry.SupportedImage() )
			{
				++skipped;
				continue;
			}
			Image image = key == "images/gamefonts_pc.iwi" ? new HudFont( entry, _files ) : new Image( entry );
			_imageNames.Add( System.IO.Path.GetFileNameWithoutExtension( key ) );
			context.Add( ResourceType.Texture, key, image );
			++textures;
			var stem = System.IO.Path.GetFileNameWithoutExtension( key );
			if ( stem.StartsWith( '~' ) || stem.StartsWith( '$' ) || stem.Contains( "_nml" )
				|| stem.Contains( "_spc" ) || stem.Contains( "_bump" ) || stem.Contains( "_normal" ) )
			{
				continue;
			}

			context.Add( ResourceType.Material, "materials/" + stem, new Surface( image ) );
			++materialCount;
		}
		Log.Info( $"MW2: {_archives.Count} archives, {textures} textures, {materialCount} basic materials, {sounds} sounds, {skipped} unsupported images." );
		RegisterZones( context, entries.Keys.ToHashSet( StringComparer.OrdinalIgnoreCase ) );
		IsMounted = textures + sounds > 0;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		foreach ( var archive in _archives )
		{
			archive.Dispose();
		}

		_archives.Clear();
		_imageNames.Clear();
		_materials.Clear();
		lock ( _zoneLock )
		{
			_recent.Clear();
		}
	}
}

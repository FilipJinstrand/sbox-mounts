namespace IW4;

public sealed partial class MW2Mount
{
	static Vector3 Normal( Zone zone, int p )
	{
		var n = new Vector3( zone.Data[p] - 127, zone.Data[p + 1] - 127, zone.Data[p + 2] - 127 );
		return n.LengthSquared > 0 ? n.Normal : Vector3.Up;
	}

	static Vertex VertexAt( Zone zone, int p, bool world )
	{
		var n = Normal( zone, p + (world ? 36 : 24) );
		var t = Normal( zone, p + (world ? 40 : 28) );
		float u = world ? zone.ReadFloat( p + 20 ) : (float)BitConverter.ToHalf( zone.Data, p + 22 );
		float v = world ? zone.ReadFloat( p + 24 ) : (float)BitConverter.ToHalf( zone.Data, p + 20 );
		return new Vertex
		{
			Position = Vec( zone, p ),
			Normal = n,
			Tangent = new Vector4( t, zone.ReadFloat( p + 12 ) ),
			Color = new Color32( 255, 255, 255, 255 ),
			TexCoord0 = new Vector4( u, v, 0, 0 )
		};
	}

	static void AddImpactSurfaces( ModelBuilder builder )
	{
		foreach ( var name in ImpactSurfaces.Names )
		{
			builder.AddSurface( Sandbox.Surface.FindByName( name ) );
		}
	}

	struct Skin
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 Indices;
		[VertexLayout.BlendWeight] public Color32 Blend;

		public Vertex V
		{
			set
			{
				Position = value.Position;
				Normal = value.Normal;
				Tangent = value.Tangent;
				Color = value.Color;
				UV = new Vector2( value.TexCoord0.x, value.TexCoord0.y );
			}
		}

		public uint Joints
		{
			set => Indices = new Color32( (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24) );
		}

		public Vector4 Weights
		{
			set
			{
				int b = Math.Clamp( (int)MathF.Round( value.y * 255 ), 0, 255 );
				int c = Math.Clamp( (int)MathF.Round( value.z * 255 ), 0, 255 - b );
				int d = Math.Clamp( (int)MathF.Round( value.w * 255 ), 0, 255 - b - c );
				Blend = new Color32( (byte)(255 - b - c - d), (byte)b, (byte)c, (byte)d );
			}
		}
	}

	// Rigid bone runs precede the vertices with one to four influences.
	// The first weight is implicit, and joint references are offsets in 64-byte steps.
	static void ReadSkinWeights( Zone zone, Zone.Part part, Skin[] skin, int offset, int boneCount )
	{
		int cursor = 0;
		int header = part.Header, vertexCount = skin.Length;
		uint Bone( int p ) => (uint)(offset + Math.Clamp( zone.ReadUInt16( p ) / 64, 0, boneCount - 1 ));
		for ( int j = 0; part.List > 0 && j < zone.ReadInt32( header + 48 ); j++ )
		{
			int list = part.List + 16 * j;
			for ( int k = 0; k < zone.ReadUInt16( list + 2 ) && cursor < vertexCount; k++ )
			{
				skin[cursor++].Joints = Bone( list );
			}
		}
		int at = part.Blend;
		Span<float> weight = stackalloc float[4];
		for ( int j = 0; zone.ReadInt64( header + 32 ) == -1 && j < 4; j++ )
		{
			for ( int k = 0; k < zone.ReadUInt16( header + 24 + 2 * j ) && cursor < vertexCount; k++ )
			{
				uint packed = Bone( at );
				at += 2;
				weight.Clear();
				weight[0] = 1;
				for ( int l = 1; l <= j; l++ )
				{
					packed |= Bone( at ) << (8 * l);
					weight[l] = zone.ReadUInt16( at + 2 ) / 65535f;
					weight[0] -= weight[l];
					at += 4;
				}
				skin[cursor].Joints = packed;
				skin[cursor++].Weights = new Vector4( weight[0], weight[1], weight[2], weight[3] );
			}
		}
	}
}

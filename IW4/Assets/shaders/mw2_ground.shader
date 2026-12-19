import sbox.surface.v1;

public struct GroundWeight
{
	public float4 Color : COLOR0;
}

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Stream( Stream.Color ), NoDepthWrite]
public struct Mw2Ground : ISurface
{
	typealias Varyings = GroundWeight;

	[Feature, Range( 0, 1 ), BlendMap( BlendMode.Alpha, BlendMode.Multiply )]
	int Multiply;

	[Opacity] Texture2D Color;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 texel = i.Sample( Color, i.Uv );
		o.Albedo = texel.rgb;
		o.Opacity = saturate( i.Varyings.Color.a ) * texel.a;
		o.Roughness = 0.96;
		o.Metalness = 0;
		o.AmbientOcclusion = 1;

		// Tire marks darken the surface below. Fade toward white for
		// multiply overlays, as in the engine's static overlay shader.
		o.Unlit = Multiply == 1;
		o.OverlayMode = Multiply == 1 ? 5 : 0;
	}
}

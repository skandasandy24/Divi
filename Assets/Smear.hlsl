// Compiled into Smear.ps with ps_2_0, which also works without a graphics card. See KineticLyrics.
sampler2D ink : register(s0); float2 along : register(c0); float4 dot : register(c1);
float4 main(float2 at : TEXCOORD) : COLOR
{
    float2 way = along.x * dot.xy + along.y * dot.zw;
    float4 all = 0;
    for (int i = -6; i <= 6; i++) all += tex2D(ink, clamp(at + way * i, 0.001, 0.999)); // Or the other edge of the picture comes in.
    return all / 13;
}

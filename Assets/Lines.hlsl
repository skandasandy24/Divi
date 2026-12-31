// Compiled into Lines.ps with ps_3_0. The wall of lines in KineticLyrics, for every pixel the way back through lens and camera.
float4 rowX : register(c0); // The camera's turn, and where it looks at on the wall, within one cell.
float4 rowY : register(c1);
float4 rowZ : register(c2); // And how far away it is.
float4 view : register(c3); // Size of the screen, 1 being half its width. Half the thickness of a line in pixels. Brightness.
float4 main(float2 at : TEXCOORD) : COLOR
{
    float2 seen = (at - 0.5) * view.xy;
    float out1 = max(length(seen), 0.0001), bend = min(out1 * 0.98, 1.45);
    float3 ray = float3(seen * tan(bend) / (out1 * 0.98), 1.5);
    float3 way = float3(dot(rowX.xyz, ray), dot(rowY.xyz, ray), dot(rowZ.xyz, ray));
    float far = rowZ.w * rowZ.z / max(way.z, 0.05);
    float2 off = way.xy * far - float2(rowX.z, rowY.z) * rowZ.w;
    float2 wall = (off + float2(rowX.w, rowY.w)) / 0.25;
    float2 pixel = sqrt(ddx(wall) * ddx(wall) + ddy(wall) * ddy(wall));
    float2 line1 = saturate(view.z + 0.5 - abs(frac(wall + 0.5) - 0.5) / max(pixel, 0.00001));
    float fade = saturate(1 - max(length(off) - 1.5, (far * 1.5 - 1.7) * 1.2) / 1.92) * (way.z > 0.05);
    float ink = max(line1.x, line1.y) * fade;
    return float4(view.www * ink, ink);
}

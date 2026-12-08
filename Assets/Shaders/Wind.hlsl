// Wind.hlsl : the root point comes from the object's own matrix, so it follows the object anywhere
void Wind_float(
    float3 PositionWS,    // Position node (World)
    float3 RootOffsetOS,  // object-space root, e.g. (0, -0.072, 0); (0,0,0) = the object's pivot
    float3 NormalWS,      // Normal Vector node (World)
    float  Time,
    float2 WindDir,
    float  Strength,
    float  Speed,
    float  GustFreq,
    float  Flutter,
    float  FlutterSpeed,
    float  Height,
    float  Mask,
    out float3 OutPositionWS)
{
    #if defined(SHADERGRAPH_PREVIEW)
    float3 rootWS = RootOffsetOS;   // the graph preview has no real object matrix
    #else
    float3 rootWS = mul(GetObjectToWorldMatrix(), float4(RootOffsetOS, 1.0)).xyz;
    #endif

    float2 dir = normalize(WindDir + 1e-5);

    float h = saturate((PositionWS.y - rootWS.y) / max(Height, 1e-3));
    float bendW = h * h * Mask;

    float phase = dot(rootWS.xz, float2(0.13, 0.27));
    float gust  = sin(Time * Speed * 0.37 + dot(rootWS.xz, dir) * GustFreq) * 0.5 + 0.5;
    float sway  = sin(Time * Speed + phase) * 0.35 + gust;

    float3 bend = float3(dir.x, 0, dir.y) * sway * Strength * bendW;

    float f = sin(Time * FlutterSpeed + dot(PositionWS, float3(1.7, 2.3, 1.1)) * 4.0);
    float3 flutter = NormalWS * f * Flutter * h * Mask;

    float3 p = PositionWS + bend + flutter;

    float3 rel     = p - rootWS;
    float  origLen = length(PositionWS - rootWS);
    OutPositionWS  = rootWS + rel * (origLen / max(length(rel), 1e-4));
}
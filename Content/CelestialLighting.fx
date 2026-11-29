#if OPENGL
#define SV_POSITION POSITION
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#else
#define VS_SHADERMODEL vs_4_0_level_9_3
#define PS_SHADERMODEL ps_4_0_level_9_3
#endif

texture NormalTexture;
sampler2D NormalSampler = sampler_state{
    Texture = <NormalTexture>;
    AddressU = Clamp;
    AddressV = Clamp;
    MinFilter = Point;
    MagFilter = Point;
};

texture YDepthTexture;
sampler2D YDepthSampler = sampler_state{
    Texture = <YDepthTexture>;
    AddressU = Clamp;
    AddressV = Clamp;
    MinFilter = Point;
    MagFilter = Point;
};

float2 ViewportSize;
float2 CameraPosition;
float3 LightDirection; // Direction pointing TO the sun/moon (Lx, Ly, Lz)
float3 LightColor;
float MaxAltitude = 350.0;
float ElevationScale = 45.0;
float StepSizePixels = 3.0;

struct VertexShaderInput {
    float4 Position : POSITION0;
    float2 TexCoord : TEXCOORD0;
};

struct VertexShaderOutput {
    float4 Position : SV_POSITION;
    float2 TexCoord : TEXCOORD0;
};

VertexShaderOutput VertexShaderFunction(VertexShaderInput input) {
    VertexShaderOutput output;
    output.Position = input.Position;
    output.TexCoord = input.TexCoord;
    return output;
}

float4 PixelShaderFunction(VertexShaderOutput input) : COLOR0{
    float2 uv = input.TexCoord;

// Normal outside loop uses standard tex2D
float4 normalRaw = tex2D(NormalSampler, uv);
float3 normal = normalize(normalRaw.rgb * 2.0 - 1.0);

// Initial surface elevation & altitude
float4 yDepthRaw = tex2D(YDepthSampler, uv);
float altitude = yDepthRaw.r * MaxAltitude;
float elevation = yDepthRaw.b * ElevationScale;
float surfaceZ = elevation + altitude;

float NdotL = max(0.0, dot(normal, LightDirection));
float shadow = 1.0;

// Directional Heightfield Raymarching
if (LightDirection.z > 0.05 && NdotL > 0.0) {
    float2 rayStep2D = -normalize(LightDirection.xy) * (StepSizePixels / ViewportSize);
    float raySlopeZ = (LightDirection.z / max(0.001, length(LightDirection.xy))) * StepSizePixels;

    float rayZ = surfaceZ + 1.5; // Offset prevents self-shadow acne
    float2 currentUV = uv;

    [loop]
    for (int i = 1; i <= 36; i++) {
        currentUV += rayStep2D;
        rayZ += raySlopeZ;

        // Early exit if ray clears world geometry
        if (rayZ > (MaxAltitude + ElevationScale)) break;

        // FIX X3526: Explicit LOD 0 sampling inside dynamic loop with break
        float4 occDepth = tex2Dlod(YDepthSampler, float4(currentUV, 0.0, 0.0));
        float occZ = (occDepth.b * ElevationScale) + (occDepth.r * MaxAltitude);

        if (occZ > rayZ) {
            shadow = 0.0;
            break;
        }
    }
}

if (NdotL <= 0.0) shadow = 0.0;

// R = Celestial Direct Diffuse * Shadow
// B = Shadow Mask (1 = Lit, 0 = In Shadow)
return float4(NdotL * shadow, 0.0, shadow, 1.0);
}

technique CelestialPass{
    pass P0 {
        VertexShader = compile VS_SHADERMODEL VertexShaderFunction();
        PixelShader = compile PS_SHADERMODEL PixelShaderFunction();
    }
};
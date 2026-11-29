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
float3 LightWorldPosition;
float3 LightColor;
float LightRadius;
float LightIntensity;
float MaxAltitude = 350.0;
float ElevationScale = 45.0;
bool CastShadows;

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

    float2 pixelWorldXY = CameraPosition + (uv - 0.5) * ViewportSize;
    float4 yDepthRaw = tex2D(YDepthSampler, uv);
    float surfaceZ = (yDepthRaw.b * ElevationScale) + (yDepthRaw.r * MaxAltitude);
    float3 pixelWorldPos = float3(pixelWorldXY, surfaceZ);

    float3 toLight = LightWorldPosition - pixelWorldPos;
    float distance = length(toLight);

    if (distance > LightRadius) discard;

    float3 lightDir = toLight / distance;

    float3 normal = normalize(tex2D(NormalSampler, uv).rgb * 2.0 - 1.0);
    float NdotL = max(0.0, dot(normal, lightDir));

    float normDist = distance / LightRadius;
    float atten = saturate(1.0 - normDist) * saturate(1.0 - normDist);
    atten *= (1.0 / (1.0 + 0.04 * distance + 0.003 * distance * distance));
    atten *= LightIntensity;

    float shadow = 1.0;
    if (CastShadows && atten > 0.02) {
        int steps = 16;
        float3 stepVector = toLight / (float)steps;
        float2 uvStep = (stepVector.xy / ViewportSize);
        float currentRayZ = surfaceZ + 1.5;
        float2 currentUV = uv;

        [loop]
        for (int i = 1; i < steps; i++) {
            currentUV += uvStep;
            currentRayZ += stepVector.z;

            // FIX X3526: Explicit LOD 0 sampling
            float4 occDepth = tex2Dlod(YDepthSampler, float4(currentUV, 0.0, 0.0));
            float occZ = (occDepth.b * ElevationScale) + (occDepth.r * MaxAltitude);

            if (occZ > currentRayZ) {
                shadow = 0.0;
                break;
            }
        }
    }

    // Accumulates into the Green channel of LightMask
    float finalLight = NdotL * atten * shadow;
    return float4(0.0, finalLight, 0.0, 0.0);
}

technique PointLightPass{
    pass P0 {
        VertexShader = compile VS_SHADERMODEL VertexShaderFunction();
        PixelShader = compile PS_SHADERMODEL PixelShaderFunction();
    }
};
Shader "Balls Out/Jelly Marble"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1, 0.88, 0.08, 1)
        _RimColor ("Rim Shade Color", Color) = (0.76, 0.48, 0.02, 1)
        _GlowColor ("Inner Subsurface Glow", Color) = (1, 0.98, 0.65, 1)
        _BackColor ("Back Depth Layer Color", Color) = (0.68, 0.46, 0.03, 1)
        _SpecStrength ("Specular Highlight", Range(0, 2)) = 1.25
        _GlowStrength ("Inner Caustic Glow", Range(0, 1.5)) = 0.62
        _Depth3D ("3D Depth Shading (Balls Out)", Range(0, 1)) = 0
        _Brightness ("Body Brightness (Balls Out)", Range(0.5, 1.2)) = 1
        _SpecSoftness ("Highlight Softness: 0 wet hotspot, 1 satin (Balls Out)", Range(0, 1)) = 0
        _PileAO ("Pile Height Occlusion (Balls Out)", Range(0, 1)) = 0
        _HazeColor ("Back Layer Haze (tank colour)", Color) = (0.37, 0.35, 0.78, 1)
        _DepthShade ("Depth Layer Brightness", Range(0.0, 1.1)) = 1.0
        _ArtTint ("Per-Marble Art Tint (RGB=Color, A=Blend)", Color) = (1, 1, 1, 0)
        [Toggle] _ZWrite ("ZWrite (off for the fake back layer)", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull", Float) = 2
        [HideInInspector] _StencilRef ("Stencil Ref", Float) = 1
        [HideInInspector] _StencilReadMask ("Stencil ReadMask", Float) = 255
        [HideInInspector] _StencilWriteMask ("Stencil WriteMask", Float) = 1
        [HideInInspector] _StencilComp ("Stencil Comp", Float) = 8
        [HideInInspector] _StencilPass ("Stencil Pass", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull [_CullMode]
            ZWrite [_ZWrite]
            ZTest LEqual

            Stencil
            {
                Ref [_StencilRef]
                ReadMask [_StencilReadMask]
                WriteMask [_StencilWriteMask]
                Comp [_StencilComp]
                Pass [_StencilPass]
            }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            // Runtime-created materials enable it, so it must be multi_compile (shader_feature would be stripped)
            #pragma multi_compile_local _ _MARBLE_IMPOSTOR
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _RimColor;
                half4 _GlowColor;
                half4 _BackColor;
                half4 _HazeColor;
                half _SpecStrength;
                half _GlowStrength;
                half _Depth3D;
                half _Brightness;
                half _SpecSoftness;
                half _PileAO;
            CBUFFER_END

            // Set every frame by BallContactShadowRenderer: depot floor height, ball radius and
            // the depot's XZ rect (minX, minZ, maxX, maxZ), all in world space.
            float _BallPileFloorY;
            float _BallPileRadius;
            float4 _BallPileRect;

            TEXTURE2D(_MarbleMatcapW); SAMPLER(sampler_MarbleMatcapW);
            TEXTURE2D(_MarbleMatcapS); SAMPLER(sampler_MarbleMatcapS);
            float _MarbleMatcapOn;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float, _DepthShade)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ArtTint)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
            #if defined(_MARBLE_IMPOSTOR)
                float3 toCamWS : TEXCOORD2;
                float2 discUV : TEXCOORD3;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            #if defined(_MARBLE_IMPOSTOR)
                // Camera-facing disc: orient toward this marble's own view ray (perspective-correct),
                // the fragment rebuilds the sphere normal from the disc coordinate.
                float3 centerWS = TransformObjectToWorld(float3(0, 0, 0));
                float radiusWS = length(TransformObjectToWorldDir(float3(1, 0, 0), false)) * 0.5;
                float3 toCam = normalize(GetCameraPositionWS() - centerWS);
                float3 camUp = UNITY_MATRIX_I_V._m01_m11_m21;
                float3 right = normalize(cross(camUp, toCam));
                float3 up = cross(toCam, right);
                float2 q = input.positionOS.xy * 2.0;
                output.positionWS = centerWS + (right * q.x + up * q.y) * radiusWS;
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = (half3)(right * q.x + up * q.y); // in-plane part, exact under linear interpolation
                output.toCamWS = toCam;
                output.discUV = q;
            #else
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
            #if defined(_MARBLE_IMPOSTOR)
                {
                    float zc = sqrt(saturate(1.0 - dot(input.discUV, input.discUV)));
                    input.normalWS = (half3)((float3)input.normalWS + input.toCamWS * zc);
                }
            #endif
                // rawDepth: 1.0 = playable front, ~0.58 = mid-back layer, ~0.24 = deeper darker back layer
                half rawDepth = (half)UNITY_ACCESS_INSTANCED_PROP(Props, _DepthShade);
                half4 artTint = (half4)UNITY_ACCESS_INSTANCED_PROP(Props, _ArtTint);
                half artWeight = saturate(artTint.a);

                half3 artBase = artTint.rgb;
                half3 artRim = artBase * half3(0.58h, 0.50h, 0.62h);
                half3 artGlow = saturate(artBase * 1.24h + half3(0.08h, 0.08h, 0.06h));
                half3 artBack = artBase * 0.54h;

                half3 effBase = lerp(_BaseColor.rgb, artBase, artWeight);
                half3 effRim = lerp(_RimColor.rgb, artRim, artWeight);
                half3 effGlow = lerp(_GlowColor.rgb, artGlow, artWeight);

                // Fast path for the bright front layer (thousands of tank marbles): the full shading
                // below is linear in base/rim/glow/haze, so its per-normal weights are pre-baked into
                // a view-space matcap by MarbleMatcapBaker. Identical look, a fraction of the ALU cost.
                UNITY_BRANCH
                if (_MarbleMatcapOn > 0.5 && rawDepth >= 0.999h)
                {
                    float3 nV = normalize(mul((float3x3)UNITY_MATRIX_V, (float3)input.normalWS));
                    float2 muv = nV.xy * 0.5 + 0.5;
                    half4 w = (half4)SAMPLE_TEXTURE2D(_MarbleMatcapW, sampler_MarbleMatcapW, muv);
                    half s = (half)SAMPLE_TEXTURE2D(_MarbleMatcapS, sampler_MarbleMatcapS, muv).r;
                    half3 fast = w.x * effBase + w.y * effRim + w.z * effGlow + w.w * _HazeColor.rgb + s * _SpecStrength;
                    return half4(fast, 1.0h);
                }

                half3 effBack = lerp(_BackColor.rgb, artBack, artWeight);

                half frontT = saturate((rawDepth - 0.60h) / 0.40h);
                half deepT = saturate((0.60h - rawDepth) / 0.40h);

                half3 n = normalize(input.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);

                // ---------------------------------------------------------------
                // Gummy / jelly-bean candy marble.
                // effBase = body (reference colour / mosaic colour), effRim = deep saturated gel,
                // effGlow = light transmitted through the gel, effBack = back layer.
                // Both back layers keep the same round shading, stepping dimmer and richer
                // into shadow so crevices read as a deep, solid, gap-free marble pile.
                // ---------------------------------------------------------------
                const half3 keyDir = half3(-0.30157h, 0.86451h, 0.40210h);
                half ndotv = saturate(dot(n, v));
                half omNdotV = 1.0h - ndotv;
                half fres = omNdotV * omNdotV;

                half3 midBase = lerp(effBack, effBase, 0.25h);
                half3 midRim = effBack * 0.78h;
                half3 midGlow = lerp(effBack, effGlow, 0.25h);

                half3 backBase = lerp(midBase, effBack * 0.58h, deepT);
                half3 backRim = lerp(midRim, effBack * 0.42h, deepT);
                half3 backGlow = lerp(midGlow, effBack * 0.65h, deepT);

                half3 baseCol = lerp(backBase, effBase, frontT);
                half3 rimCol = lerp(backRim, effRim, frontT);
                half3 glowCol = lerp(backGlow, effGlow, frontT);

                // Gel body: thick centre slightly deeper & richer, thinner edge saturated
                half3 body = lerp(rimCol, baseCol, smoothstep(0.0h, 0.55h, ndotv));
                half3 deepCore = lerp(baseCol, rimCol, 0.30h);
                body = lerp(body, deepCore, (ndotv * ndotv * ndotv) * 0.30h);

                // Soft wrapped key light (gel never goes black)
                half ndotl = dot(n, keyDir);
                half wrapL = saturate(ndotl * 0.5h + 0.5h);
                // Balls Out: _Depth3D widens the light-to-shadow range so the ball reads as a sphere
                half shadeFlat = lerp(0.84h, 1.07h, wrapL);
                half shadeDeep = lerp(0.36h, 1.16h, wrapL * wrapL * (3.0h - 2.0h * wrapL));
                body *= lerp(shadeFlat, shadeDeep, _Depth3D);

                // Light transmitted through the gel, leaking out of the edge opposite the key
                half exitL = saturate(-ndotl * 0.5h + 0.5h);
                half transmit = pow(max(exitL, 1e-4h), 2.2h) * (0.25h + 0.75h * fres);
                body = lerp(body, glowCol, saturate(transmit * 0.70h * _GlowStrength * (1.0h - 0.75h * _Depth3D)));

                // Inner caustic: a soft bright pool inside the far side of the gel
                half3 causticDir = normalize(-keyDir + v * 1.6h);
                half ndotc = saturate(dot(n, causticDir));
                half c2 = ndotc * ndotc;
                half caustic = (c2 * c2 * ndotc) * 0.30h * _GlowStrength;
                body += glowCol * caustic;

                // Contact shade underneath so marbles nest into the pile
                half underside = saturate(-n.y * 0.85h + 0.05h);
                body = lerp(body, rimCol * 0.92h, underside * 0.30h);

                // Thin translucent skin: the edge lets a little of the tank colour through
                body = lerp(body, lerp(glowCol, _HazeColor.rgb, 0.35h * frontT), fres * 0.22h * (1.0h - 0.8h * _Depth3D));

                // Wet candy highlights: broad sheen, crisp hotspot, small secondary glint
                half3 h = normalize(keyDir + v);
                half ndoth = saturate(dot(n, h));
                half p2 = ndoth * ndoth;
                half p4 = p2 * p2;
                half p8 = p4 * p4;
                half p16 = p8 * p8;
                half p22 = p16 * p4 * p2;
                half p30 = p16 * p8 * p4 * p2;
                half p60 = p30 * p30;
                half p120 = p60 * p60;
                half p240 = p120 * p120;
                half spec = p22 * 0.16h + lerp(p240 * 0.95h, p60 * 0.38h, _SpecSoftness);
                const half3 glintDir = half3(0.69854h, 0.54331h, -0.46569h);
                half ndotg = saturate(dot(n, normalize(glintDir + v)));
                half g2 = ndotg * ndotg;
                half g4 = g2 * g2;
                half g8 = g4 * g4;
                half g15 = g8 * g4 * g2 * ndotg;
                half g30 = g15 * g15;
                half g60 = g30 * g30;
                spec += (g60 * g60) * 0.25h * (1.0h - _SpecSoftness);
                half backSpecScale = lerp(0.34h, 0.12h, deepT);
                spec *= _SpecStrength * lerp(backSpecScale, 1.0h, frontT);

                half3 color = body * _Brightness + spec;

                // Balls Out: occluded rim on the side turned away from the key light
                half awayL = saturate(0.35h - ndotl * 0.9h);
                color *= 1.0h - _Depth3D * (0.28h * fres + 0.50h * fres * awayL);

                // Balls Out: ambient occlusion by height inside the pile. Surfaces low in the heap
                // (crevices, balls sitting lower than their neighbours) darken, tops stay lit.
                {
                    float3 pw = input.positionWS;
                    half inPile = (half)(step(_BallPileRect.x, pw.x) * step(pw.x, _BallPileRect.z) *
                                         step(_BallPileRect.y, pw.z) * step(pw.z, _BallPileRect.w));
                    half hgt = (half)((pw.y - _BallPileFloorY) / max(_BallPileRadius * 2.0, 1e-4));
                    half ao = smoothstep(0.55h, 1.30h, hgt);
                    // Sink toward the ball's own deep gel tone (not grey), so low balls stay rich.
                    half k = _PileAO * inPile;
                    color = lerp(color, rimCol * 0.55h, (1.0h - ao) * k * 0.80h);
                    color *= 1.0h + 0.06h * ao * k;
                }

                // Back layers: step darker into the pile shadow with a whisper of tank haze
                half backDim = lerp(0.84h, 0.56h, deepT);
                half3 backHaze = lerp(_HazeColor.rgb, _HazeColor.rgb * 0.45h, deepT);
                half backHazeWeight = lerp(0.06h, 0.10h, deepT);
                color = lerp(lerp(color * backDim, backHaze, backHazeWeight), color, frontT);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}

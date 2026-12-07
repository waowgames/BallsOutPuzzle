Shader "Money Design/Soft Plastic"
{
    Properties
    {
        _BaseColor ("Color", Color) = (1,1,1,1)
        _Gloss ("Soft highlight", Range(0,1)) = 0.35
        _Shade ("Side shading", Range(0,1)) = 0.35
        _Gradient ("Background gradient", Range(0,1)) = 0
        _FakeInset ("Grid inset shading", Range(0,1)) = 0
        _BallStyle ("Ball soft highlight", Range(0,1)) = 0
        [Toggle(_BOX_GLASS)] _BoxGlass ("Recessed box shading", Float) = 0
        _InnerColor ("Box interior", Color) = (0.1,0.1,0.2,1)
        _InnerHighlight ("Box inner top highlight", Range(0,1)) = 0.25
        [HideInInspector] _BoxBounds ("Box bounds", Vector) = (-0.5,0.5,-0.5,0.5)
        [Toggle(_MYSTERY_PATTERN)] _MysteryPattern ("Hidden box question marks", Float) = 0
        _MysteryScrollSpeed ("Question mark scroll speed", Range(0,1)) = 0.12
        _MysteryDensity ("Question marks per cell axis", Range(1,5)) = 3
        _MysteryShineSpeed ("White stripe speed", Range(0,1)) = 0.35
        _MysteryShineStrength ("White stripe brightness", Range(0,1)) = 0.7
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One Zero
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _MYSTERY_PATTERN
            #pragma shader_feature_local _BOX_GLASS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor, _InnerColor;
                half _Gloss, _Shade, _Gradient, _FakeInset, _BallStyle, _InnerHighlight;
                half _MysteryPattern;
                half _BoxGlass;
                half _MysteryDensity;
                half _MysteryScrollSpeed, _MysteryShineSpeed, _MysteryShineStrength;
            CBUFFER_END
            UNITY_INSTANCING_BUFFER_START(PerBox)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BoxBounds)
            UNITY_INSTANCING_BUFFER_END(PerBox)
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
                float3 positionOS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionOS = input.positionOS.xyz;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half3 normal = normalize(input.normalWS);
                if (_BallStyle > 0.5)
                {
                    // Candy plastic: saturated core shadow, coloured bounce rim and a crisp glint.
                    // No shadow maps, extra renderers, textures or per-ball materials.
                    half3 viewDir = GetWorldSpaceNormalizeViewDir(input.positionWS);
                    // Upper-left key for the 65 degree board camera.
                    half3 keyLight = normalize(half3(-0.45, 0.82, 0.34));
                    half3 base = _BaseColor.rgb;
                    half wrap = saturate(dot(normal, keyLight) * 0.5 + 0.5);
                    half facing = saturate(dot(normal, viewDir));
                    half halfDot = saturate(dot(normal, normalize(keyLight + viewDir)));
                    // Shading by the base colour itself deepens the hue instead of greying it;
                    // near-white balls shade toward a cool lavender instead.
                    half3 deep = lerp(base * base * 0.45, half3(0.36, 0.36, 0.55), min(base.r, min(base.g, base.b)) * 0.5);
                    half3 body = lerp(deep, base, smoothstep(0.25, 0.95, wrap));
                    // Packed neighbours stay readable as separate spheres.
                    body *= lerp(0.55, 1.0, smoothstep(0.0, 0.6, facing));
                    // Fake contact shadow where the ball rests on the board.
                    body *= lerp(0.72, 1.0, smoothstep(-0.7, 0.3, normal.y));
                    half rimLight = pow(1 - facing, 2.5) * saturate(dot(normal, normalize(half3(0.6, -0.3, -0.74))));
                    body += base * rimLight * 0.6;
                    body += lerp(base, half3(1, 1, 1), 0.5) * pow(halfDot, 10.0) * 0.24;
                    body += smoothstep(0.962, 0.988, halfDot) * (0.5 + _Gloss * 0.6);
                    return half4(body, 1);
                }
                half3 faceNormal = normalize(cross(ddy(input.positionWS), ddx(input.positionWS)));
                half flatTop = step(0.999, abs(faceNormal.y));
                // Flat tray floors must not inherit triangular highlights from the rim normals.
                normal = normalize(lerp(normal, half3(0, 1, 0), flatTop));
                // A broad studio reflection plus a small hot spot keeps the plastic saturated.
                half3 light = normalize(half3(-0.38, 0.82, 0.44));
                half diffuse = saturate(dot(normal, light));
                half shade = 1 - _Shade + _Shade * diffuse / light.y;
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half reflection = saturate(dot(normal, normalize(light + view)));
                half specular = pow(reflection, 80);
                half softReflection = pow(reflection, 12);
                half rim = pow(1 - saturate(dot(normal, view)), 4);
                half3 highlightTint = lerp(_BaseColor.rgb, half3(1, 1, 1), 0.32);
                half3 surface = _BaseColor.rgb * shade;
                #if defined(_BOX_GLASS)
                // Box walls turn toward their own interior hue instead of greying out.
                surface = lerp(lerp(_InnerColor.rgb, _BaseColor.rgb, 0.45), _BaseColor.rgb, shade);
                #endif
                half3 color = surface + _Gloss *
                    (highlightTint * softReflection * 0.24 + specular * 0.65 + rim * 0.12);
                // Recessed grid cells get painted edge light/shadow without extra geometry.
                if (_FakeInset > 0)
                {
                    half topShadow = smoothstep(0.25, 0.46, input.positionOS.z);
                    half leftShadow = 1 - smoothstep(-0.46, -0.25, input.positionOS.x);
                    half bottomLight = 1 - smoothstep(-0.47, -0.33, input.positionOS.z);
                    half rightLight = smoothstep(0.33, 0.47, input.positionOS.x);
                    color *= lerp(1, 1 - 0.42 * max(topShadow, leftShadow) +
                        0.16 * max(bottomLight, rightLight), _FakeInset * flatTop);
                }
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                half gradient = saturate(1 - length((screenUV - float2(0.50, 0.52)) * float2(1.35, 1.2)));
                color *= lerp(1, 0.52 + gradient * 0.65, _Gradient);
                #if defined(_MYSTERY_PATTERN)
                // Animate on the GPU, sharing one material across all hidden boxes.
                float2 p = frac(input.positionOS.xz * _MysteryDensity + 0.5 +
                    _Time.y * _MysteryScrollSpeed * float2(0.5, 1)) - 0.5;
                float2 hook = p - float2(0, 0.12);
                float ring = abs(length(hook) - 0.14) - 0.035;
                ring = max(ring, min(-hook.x, -hook.y));
                float stem = max(abs(p.x) - 0.035, abs(p.y + 0.065) - 0.065);
                float dotMark = length(p - float2(0, -0.24)) - 0.043;
                float distance = min(ring, min(stem, dotMark));
                float aa = max(fwidth(distance), 0.001);
                half mark = 1 - smoothstep(-aa, aa, distance);
                float3 localFace = normalize(cross(ddy(input.positionOS), ddx(input.positionOS)));
                mark *= step(0.9, abs(localFace.y));
                color = lerp(color, half3(0.92, 0.92, 0.92) * shade, mark);
                float stripePosition = dot(input.positionOS.xz, float2(0.25, 0.15));
                float stripe = abs(frac(stripePosition - _Time.y * _MysteryShineSpeed) - 0.5);
                half shine = (1 - smoothstep(0.025, 0.10, stripe)) *
                    _MysteryShineStrength * step(0.9, abs(localFace.y));
                color = lerp(color, half3(1, 1, 1), shine);
                #endif
                #if defined(_BOX_GLASS)
                // One continuous well: bright lip -> inner walls darkening toward the floor -> a
                // dark floor with soft contact shadow. No highlight inside the well, so it never
                // reads as a second box nested inside the first.
                // Mesh rings: base to 0.024, outer wall to 0.266, lip at 0.29, inner wall 0.266
                // down to 0.084, floor chamfer to the floor at 0.06.
                float4 box = UNITY_ACCESS_INSTANCED_PROP(PerBox, _BoxBounds);
                float3 p = input.positionOS;
                half dLeft = abs(p.x - box.x), dRight = abs(box.y - p.x);
                half dNear = abs(p.z - box.z), dFar = abs(box.w - p.z);
                half outerEdge = min(min(dLeft, dRight), min(dNear, dFar));
                half insideWell = step(0.05, outerEdge);
                // The interior is lifted toward the box colour so the well stays readable, not black.
                half3 interior = lerp(_InnerColor.rgb, _BaseColor.rgb, 0.24);
                half3 wallTop = lerp(interior, _BaseColor.rgb, 0.66);

                // Inner walls and the floor chamfer: a height gradient with a dark contact crease.
                half wallT = saturate((p.y - 0.06) / 0.206);
                half3 wallColor = lerp(interior * 0.72, wallTop, wallT * wallT * (3 - 2 * wallT));
                // Walls facing the key light catch a little more of it; walls in shadow fall off.
                half2 wallDir = normal.xz / max(length(normal.xz), 0.001);
                half wallLit = saturate(dot(wallDir, normalize(light.xz)) * 0.5 + 0.5);
                wallColor *= lerp(0.88, 1.05, wallLit);
                // The lip's inner bevel (0.056..0.08 from the bounds) joins the wall, so the lip ends
                // in one soft edge instead of a second bright line framing the well.
                half innerWall = (1 - flatTop) * smoothstep(0.058, 0.076, outerEdge);

                // Floor: the well's darkest broad area, shadowed under the far and left walls
                // (the key comes from the upper left) with a gentle occlusion along every edge.
                half floorFace = (1 - smoothstep(0.19, 0.2, p.y)) * flatTop * insideWell;
                half castShadow = max(1 - smoothstep(0.10, 0.34, dFar), 1 - smoothstep(0.10, 0.26, dLeft));
                half edgeOcclusion = 1 - smoothstep(0.10, 0.22, outerEdge);
                half3 floorColor = interior * (0.96 + 0.06 * _InnerHighlight) *
                    (1 - 0.13 * castShadow) * (1 - 0.08 * edgeOcclusion);

                color = lerp(color, wallColor, innerWall);
                color = lerp(color, floorColor, floorFace);
                // Grazing rim light only on the outside walls, never inside the well.
                half outerWall = (1 - insideWell) * smoothstep(0.03, 0.06, p.y) *
                    (1 - smoothstep(0.245, 0.266, p.y));
                color += outerWall * rim * lerp(_BaseColor.rgb, half3(1, 1, 1), 0.5) * 0.18;
                return half4(color, 1);
                #else
                return half4(color, 1);
                #endif
            }
            ENDHLSL
        }
    }
}

Shader "Balls Out/Box Outline"
{
    Properties
    {
        _Color ("Top Color", Color) = (1, 0.95, 0.8, 1)
        _BottomColor ("Bottom Color", Color) = (1, 0.76, 0.42, 1)
        _Height ("Rim Height (object units)", Float) = 0.29
    }
    SubShader
    {
        // Inverted hull: only the back faces of a slightly larger box shell draw, so the
        // shell shows as a solid rim wherever it sticks out past the box silhouette.
        // A gentle vertical gradient (light at the lip, warmer at the base) keeps it soft.
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+10" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _BottomColor;
                float _Height;
            CBUFFER_END
            struct Attributes
            {
                float4 positionOS : POSITION;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float height : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.height = input.positionOS.y / max(_Height, 0.0001);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half t = smoothstep(0.0h, 1.0h, saturate((half)input.height));
                return lerp(_BottomColor, _Color, t);
            }
            ENDHLSL
        }
    }
}

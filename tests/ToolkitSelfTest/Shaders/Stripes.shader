// The self-test's copy of the guide's stripes shader (mod-development/shaders.md): a surface shader, so Unity adds the fog.
Shader "CwanSelfTest/Stripes"
{
    Properties
    {
        _ColorA ("First colour", Color) = (1, 0.45, 0.1, 1)
        _ColorB ("Second colour", Color) = (0.1, 0.3, 0.9, 1)
        _Width ("Stripe width (m)", Float) = 0.25
        _Speed ("Speed (m per second)", Float) = 0.2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0

        fixed4 _ColorA, _ColorB;
        float _Width, _Speed;

        struct Input { float3 worldPos; };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float s = (IN.worldPos.y + _Time.y * _Speed) / max(_Width, 0.01);
            o.Albedo = frac(s * 0.5) < 0.5 ? _ColorA.rgb : _ColorB.rgb;
            o.Smoothness = 0.2;
        }
        ENDCG
    }
}

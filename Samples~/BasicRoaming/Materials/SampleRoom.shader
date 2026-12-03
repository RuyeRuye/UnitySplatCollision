Shader "Splat Collision/Basic Roaming Room"
{
    Properties { _Color("Color",Color)=(.3,.5,.65,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            struct Input { float4 vertex:POSITION; float3 normal:NORMAL; };
            struct Output { float4 position:SV_POSITION; float brightness:TEXCOORD0; };
            Output vert(Input v) { Output o; o.position=UnityObjectToClipPos(v.vertex); o.brightness=.4+.6*abs(dot(UnityObjectToWorldNormal(v.normal),normalize(float3(.3,.8,.5)))); return o; }
            float4 frag(Output i):SV_Target { return float4(_Color.rgb*i.brightness,1); }
            ENDHLSL
        }
    }
}

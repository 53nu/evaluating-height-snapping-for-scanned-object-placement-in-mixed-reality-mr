Shader "RoomScan/ObjectMesh"
{
    Properties
    {
        _Shading ("Shape shading", Float) = 0
        _CameraTexture ("Camera texture", 2D) = "white" {}
        _UseCameraTexture ("Use camera texture", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float _Shading;
            float _UseCameraTexture;
            sampler2D _CameraTexture;
            struct appdata { float4 vertex:POSITION; float3 normal:NORMAL; fixed4 color:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 vertex:SV_POSITION; float3 normal:TEXCOORD0; float2 uv:TEXCOORD1; fixed4 color:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex=UnityObjectToClipPos(v.vertex); o.normal=UnityObjectToWorldNormal(v.normal); o.color=v.color; o.uv=v.uv;
                return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float diffuse=dot(normalize(i.normal),float3(.35,.82,.45))*.5+.5;
                fixed3 colour=i.color.rgb;
                if(_UseCameraTexture>.5&&i.uv.x>=0) colour=tex2D(_CameraTexture,i.uv).rgb;
                return fixed4(colour*lerp(1,.55+.45*diffuse,_Shading),1);
            }
            ENDCG
        }
    }
}

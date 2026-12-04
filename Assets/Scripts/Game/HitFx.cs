using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 펀치·박치기·기절 이펙트 (게임 화면 전용, 물리에 영향 없음).
    /// 맞은 자리에 번쩍이는 구와 불꽃 조각이 튀고, 강한 타격은 화면이 흔들린다.
    /// ArenaGame이 FighterController.OnHit을 구독해서 부른다. 학습 빌드에서는 구독하지 않는다.
    /// </summary>
    public class HitFx : MonoBehaviour
    {
        public enum Kind { Punch, Headbutt, StunKO }

        static Material punchMat, headMat, stunMat, sparkMat;

        static Material Mat(Color c)
        {
            var m = new Material(Shader.Find("Standard"));
            m.color = c;
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * 2.5f);
            return m;
        }

        static GameObject Prim(PrimitiveType t, Material m, Vector3 pos, float size)
        {
            var g = GameObject.CreatePrimitive(t);
            Destroy(g.GetComponent<Collider>());
            g.GetComponent<Renderer>().sharedMaterial = m;
            g.transform.position = pos;
            g.transform.localScale = Vector3.one * size;
            return g;
        }

        public static void Spawn(Vector3 pos, Vector3 dir, Kind kind)
        {
            if (punchMat == null)
            {
                punchMat = Mat(new Color(1f, 0.85f, 0.3f));
                headMat = Mat(new Color(1f, 0.35f, 0.15f));
                stunMat = Mat(new Color(0.55f, 0.75f, 1f));
                sparkMat = Mat(new Color(1f, 0.95f, 0.6f));
            }
            var mat = kind == Kind.Punch ? punchMat : kind == Kind.Headbutt ? headMat : stunMat;
            float flash = kind == Kind.Punch ? 0.45f : kind == Kind.Headbutt ? 0.9f : 1.2f;
            int sparks = kind == Kind.Punch ? 7 : kind == Kind.Headbutt ? 16 : 12;

            var root = new GameObject("HitFx").AddComponent<HitFx>();
            root.flash = Prim(PrimitiveType.Sphere, mat, pos, 0.1f).transform;
            root.flashSize = flash;
            root.sparks = new Transform[sparks];
            root.vel = new Vector3[sparks];
            for (int i = 0; i < sparks; i++)
            {
                root.sparks[i] = Prim(PrimitiveType.Cube, kind == Kind.StunKO ? stunMat : sparkMat, pos, 0.06f).transform;
                Vector3 v = Random.onUnitSphere;
                if (dir.sqrMagnitude > 0.01f) v = (v + dir.normalized * 1.2f).normalized;
                root.vel[i] = v * Random.Range(2.5f, kind == Kind.Punch ? 4.5f : 7f) + Vector3.up * 1.5f;
            }
            if (kind != Kind.Punch) FightCamera.Shake(kind == Kind.Headbutt ? 0.25f : 0.18f, kind == Kind.Headbutt ? 0.12f : 0.08f);
        }

        Transform flash;
        float flashSize;
        Transform[] sparks;
        Vector3[] vel;
        float t;
        const float Life = 0.45f;

        void Update()
        {
            t += Time.deltaTime;
            // 번쩍: 0.07초에 최대 크기, 그 뒤 작아지며 사라짐
            float f = t < 0.07f ? t / 0.07f : Mathf.Max(0f, 1f - (t - 0.07f) / 0.25f);
            flash.localScale = Vector3.one * (flashSize * f + 0.001f);
            float s = Mathf.Max(0f, 1f - t / Life);
            for (int i = 0; i < sparks.Length; i++)
            {
                vel[i] += Physics.gravity * Time.deltaTime;
                sparks[i].position += vel[i] * Time.deltaTime;
                sparks[i].Rotate(720f * Time.deltaTime, 360f * Time.deltaTime, 0f);
                sparks[i].localScale = Vector3.one * 0.07f * s;
            }
            if (t >= Life)
            {
                Destroy(flash.gameObject);
                foreach (var sp in sparks) Destroy(sp.gameObject);
                Destroy(gameObject);
            }
        }
    }
}

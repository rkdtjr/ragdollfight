using System;
using System.Collections.Generic;
using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// Chunky 체형용 매끈한 피부: 몸 전체를 하나의 SkinnedMesh로 만들어 11개 부위(rigidbody)에 skinning.
    /// 관절에서 이음새 없이 같이 휨 (몸통·머리 일체형, 짧은 다리, 벙어리장갑 손, 큰 발).
    /// 모든 조각은 선 자세(rest)에서 수직축 회전체(lathe) → 반지름 profile + 높이별 bone weight.
    /// 충돌·질량에는 영향 없음 (보이기만). 기존 부위 renderer는 끔
    /// </summary>
    public static class RagdollSkin
    {
        class Builder
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<BoneWeight> w = new List<BoneWeight>();
            public readonly List<int>[] tris;
            public Builder(int submeshes)
            {
                tris = new List<int>[submeshes];
                for (int i = 0; i < submeshes; i++) tris[i] = new List<int>();
            }
        }

        /// <summary>(y, r) 점들을 Catmull-Rom으로 매끄럽게 보간 (구간마다 smoothstep이면 마디마다 평평한 띠가 생김)</summary>
        static float Profile((float y, float r)[] k, float y)
        {
            bool desc = k[0].y > k[k.Length - 1].y;
            for (int i = 0; i < k.Length - 1; i++)
            {
                float a = k[i].y, b = k[i + 1].y;
                bool inside = desc ? (y <= a && y >= b) : (y >= a && y <= b);
                if (!inside) continue;
                float t = Mathf.Abs(b - a) < 1e-6f ? 0f : (y - a) / (b - a);
                float p0 = k[Mathf.Max(0, i - 1)].r, p1 = k[i].r, p2 = k[i + 1].r, p3 = k[Mathf.Min(k.Length - 1, i + 2)].r;
                // 끝(반지름 0) 근처는 둥근 뚜껑: 원 모양 보간
                if (i == 0 && p1 == 0f) return p2 * Mathf.Sqrt(Mathf.Clamp01(1f - (1f - t) * (1f - t)));
                if (i == k.Length - 2 && p2 == 0f) return p1 * Mathf.Sqrt(Mathf.Clamp01(1f - t * t));
                float t2 = t * t, t3 = t2 * t;
                float r = 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                return Mathf.Max(0f, r);
            }
            return 0f;
        }

        /// <summary>반구 knots: 중심 높이 yc, 반지름 R, up = 위쪽 반구. 위→아래(또는 아래→위) 순서로 끝 반지름 0</summary>
        static (float, float)[] Dome(float yc, float R, bool up, int n = 6)
        {
            var k = new (float, float)[n + 1];
            for (int i = 0; i <= n; i++)
            {
                float a = (float)(n - i) / n * Mathf.PI * 0.5f;   // 끝(0) → 적도
                k[i] = (yc + (up ? 1f : -1f) * R * Mathf.Sin(a), R * Mathf.Cos(a));
            }
            k[0].Item2 = 0f;
            return k;
        }

        static (float, float)[] Cat(params (float, float)[][] parts)
        {
            var l = new List<(float, float)>();
            foreach (var p in parts) l.AddRange(p);
            return l.ToArray();
        }

        static BoneWeight Blend(int b0, int b1, float t)
        {
            t = Mathf.Clamp01(t);
            t = t * t * (3f - 2f * t);
            if (b0 == b1 || t <= 0f) return new BoneWeight { boneIndex0 = b0, weight0 = 1f };
            if (t >= 1f) return new BoneWeight { boneIndex0 = b1, weight0 = 1f };
            return new BoneWeight { boneIndex0 = b0, weight0 = 1f - t, boneIndex1 = b1, weight1 = t };
        }

        /// <summary>
        /// 수직 회전체. knots = (높이, 반지름) 위→아래 또는 아래→위, 양 끝 반지름 0 = 닫힌 끝.
        /// scale = (x폭, z깊이) 배율, weight(y) = 높이별 bone weight, sub(y) = 높이별 submesh
        /// </summary>
        static void Lathe(Builder B, Vector3 center, (float y, float r)[] knots, Vector2 scale, int rings, int segs,
                          Func<float, BoneWeight> weight, Func<float, int> sub, Func<float, float, float> radMul = null,
                          Func<float, float, BoneWeight> weightAt = null)
        {
            float y0 = knots[0].y, y1 = knots[knots.Length - 1].y;
            int start = B.v.Count;
            Vector3 P(float u, float th)
            {
                float y = Mathf.Lerp(y0, y1, u);
                float r = Profile(knots, y) * (radMul != null ? radMul(y, th) : 1f);
                return center + new Vector3(Mathf.Cos(th) * r * scale.x, y - center.y, Mathf.Sin(th) * r * scale.y);
            }
            bool upward = y1 > y0;
            for (int i = 0; i <= rings; i++)
            {
                float u = (float)i / rings;
                float y = Mathf.Lerp(y0, y1, u);
                for (int j = 0; j <= segs; j++)
                {
                    float th = (float)j / segs * Mathf.PI * 2f;
                    Vector3 p = P(u, th);
                    // 법선: 수치 미분 (끝점은 축 방향)
                    float du = 1e-3f, dth = 1e-3f;
                    // 미분을 단위 크기로 (Vector3.normalized는 길이 1e-5 미만이면 0을 돌려줌)
                    Vector3 tu = (P(Mathf.Clamp01(u + du), th) - P(Mathf.Clamp01(u - du), th)) / (2f * du);
                    Vector3 tt = (P(u, th + dth) - P(u, th - dth)) / (2f * dth);
                    Vector3 nn = Vector3.Cross(tt, tu);
                    if (!upward) nn = -nn;
                    if (nn.sqrMagnitude < 1e-12f) nn = (i == 0 ? -1f : 1f) * (upward ? Vector3.up : Vector3.down) * (i == 0 ? 1f : 1f);
                    if (i == 0 && nn.sqrMagnitude < 1e-10f) nn = upward ? Vector3.down : Vector3.up;
                    Vector3 radial = p - new Vector3(center.x, p.y, center.z);
                    nn = nn.normalized;
                    if (radial.sqrMagnitude > 1e-8f && Vector3.Dot(nn, radial) < 0f) nn = -nn;
                    if (i == 0 || i == rings) nn = (i == 0) == upward ? Vector3.down : Vector3.up;
                    B.v.Add(p);
                    B.n.Add(nn);
                    B.w.Add(weightAt != null ? weightAt(y, th) : weight(y));
                }
            }
            for (int i = 0; i < rings; i++)
            {
                float ym = Mathf.Lerp(y0, y1, (i + 0.5f) / rings);
                var t = B.tris[sub(ym)];
                for (int j = 0; j < segs; j++)
                {
                    int a = start + i * (segs + 1) + j, b = a + 1, c = a + segs + 1, d = c + 1;
                    if (upward) { t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(d); }
                    else { t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(d); t.Add(c); }
                }
            }
        }

        static (float, float)[] Reverse((float, float)[] a) { var b = ((float, float)[])a.Clone(); Array.Reverse(b); return b; }

        // 치수 (어깨 관절 = Ragdoll.ChunkyShoulderX·Y, 팔 길이 0.56)
        public static float shoulderBall = 0.05f, mittenR = 0.135f;
        // 어깨 둔덕: 옆 반지름 배율 +bulge, 중심 높이·폭, 각도 집중 (cos^2k), 위팔 따라가는 비율
        public static float shoulderBulge = 0.14f, shoulderBumpY = 1.05f, shoulderBumpW = 0.13f, shoulderSharp = 1f, shoulderFollow = 0.15f;

        static Material Mat(Color c, float gloss)
        {
            var m = new Material(Shader.Find("Standard")) { name = "Skin_Mat" };
            m.SetColor("_Color", c);
            m.SetFloat("_Glossiness", gloss);
            return m;
        }

        /// <summary>Chunky 체형 (Ragdoll.BuildChunky 치수)에 피부 입히기</summary>
        public static void ApplyChunky(Ragdoll rd, Color color)
        {
            Transform root = rd.transform;
            var bones = new Transform[Ragdoll.PartCount];
            for (int i = 0; i < bones.Length; i++) bones[i] = rd.bodies[i].transform;
            int H = (int)Part.Hips, C = (int)Part.Chest, Hd = (int)Part.Head;

            // submesh 0 = 몸, 1 = 바지, 2 = 장갑, 3 = 신발
            var B = new Builder(4);
            const int segs = 28;

            // 몸통 + 머리 일체 (목 살짝 잘록)
            // 정수리는 반구 (중심 1.42, 반지름 0.28): 끝을 납작한 타원으로 닫으면 경계에 각진 띠가 생김
            var torso = Cat(new (float, float)[]
            {
                (0.24f, 0f), (0.28f, 0.16f), (0.36f, 0.25f), (0.50f, 0.31f), (0.70f, 0.35f), (0.90f, 0.355f),
                (1.04f, 0.335f), (1.14f, 0.305f), (1.22f, 0.285f), (1.32f, 0.282f),
            }, Reverse(Dome(1.42f, 0.28f, true, 7)));
            // 어깨 둔덕: 어깨 관절 높이(1.08) 옆면(θ = 0, π)을 넓혀 어깨 공이 반쯤 묻히게
            // 어깨 둔덕 강도 (y, θ): 옆(θ = 0 → +x 오른쪽, π → 왼쪽)으로, 관절 높이 근처에서 최대
            Func<float, float, float> bumpAt = (y, th) =>
            {
                float c = Mathf.Cos(th); c *= c;
                c = Mathf.Pow(c, shoulderSharp);
                float b = Mathf.Exp(-Mathf.Pow((y - shoulderBumpY) / shoulderBumpW, 2f));
                return b * c;
            };
            Func<float, BoneWeight> torsoW = y => y < 0.60f ? Blend(H, H, 0f) : y < 0.80f ? Blend(H, C, (y - 0.60f) / 0.20f) : y < 1.13f ? Blend(C, C, 0f) : Blend(C, Hd, (y - 1.13f) / 0.14f);
            int uaR = (int)Part.UpperArmR, uaL = (int)Part.UpperArmL;
            Lathe(B, new Vector3(0f, 0.9f, 0f), torso, new Vector2(1f, 0.9f), 64, 40, torsoW,
                y => y < 0.57f ? 1 : 0, (y, th) => 1f + shoulderBulge * bumpAt(y, th),
                (y, th) =>
                {
                    // 둔덕은 일부 위팔을 따라감 (어깨 근육): 몸통 weight 하나 + 위팔 weight
                    var bw = torsoW(y);
                    float wa = shoulderFollow * bumpAt(y, th);
                    if (wa < 0.01f || bw.weight1 > 0f) return bw;
                    return new BoneWeight { boneIndex0 = bw.boneIndex0, weight0 = 1f - wa, boneIndex1 = Mathf.Cos(th) > 0f ? uaR : uaL, weight1 = wa };
                });

            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                int ua = (int)(side == 0 ? Part.UpperArmL : Part.UpperArmR), la = (int)(side == 0 ? Part.LowerArmL : Part.LowerArmR);
                int ul = (int)(side == 0 ? Part.UpperLegL : Part.UpperLegR), ll = (int)(side == 0 ? Part.LowerLegL : Part.LowerLegR);

                // 팔: 어깨(몸통 속) → 팔꿈치 → 벙어리장갑
                // 팔: 어깨 공(관절 중심 1.08에 중심 → 어느 방향으로 돌아도 몸통과 이음새 유지) → 위팔 → 팔꿈치 → 벙어리장갑 공
                float sy = Ragdoll.ChunkyShoulderY;
                // 윗부분은 관절 중심에서 가늘게 시작 → 몸통 속에 묻힘 (어느 방향으로 돌아도 뿌리가 몸통 밖으로 안 나옴)
                var arm = Cat(Dome(sy, shoulderBall, true, 6), new (float, float)[]
                {
                    (sy - 0.06f, 0.088f), (sy - 0.12f, 0.102f), (sy - 0.18f, 0.092f), (sy - 0.27f, 0.092f), (sy - 0.36f, 0.100f), (sy - 0.425f, 0.112f),
                }, Reverse(Dome(sy - 0.515f, mittenR, false, 6)));
                Lathe(B, new Vector3(Ragdoll.ChunkyShoulderX * s, 0.8f, 0f), arm, new Vector2(1f, 1f), 40, 20,
                    y => y > sy - 0.22f ? Blend(ua, ua, 0f) : y > sy - 0.34f ? Blend(la, ua, (y - (sy - 0.34f)) / 0.12f) : Blend(la, la, 0f),
                    y => y < sy - 0.46f ? 2 : 0);

                // 다리: 골반 속 → 짧고 굵게 → 발목
                var leg = new (float, float)[]
                {
                    (0.47f, 0f), (0.43f, 0.10f), (0.36f, 0.125f), (0.24f, 0.115f), (0.14f, 0.105f), (0.08f, 0.09f), (0.05f, 0f),
                };
                Lathe(B, new Vector3(0.14f * s, 0.25f, 0f), leg, new Vector2(1f, 1f), 20, 16,
                    y => y > 0.40f ? Blend(ul, H, (y - 0.40f) / 0.07f * 0.6f) : y > 0.27f ? Blend(ul, ul, 0f) : y > 0.17f ? Blend(ll, ul, (y - 0.17f) / 0.10f) : Blend(ll, ll, 0f),
                    y => 1);

                // 발: 앞으로 긴 납작한 타원 (신발)
                var foot = new (float, float)[] { (0.0f, 0f), (0.012f, 0.8f), (0.05f, 1f), (0.10f, 0.85f), (0.135f, 0f) };
                Lathe(B, new Vector3(0.14f * s, 0.07f, 0.055f), foot, new Vector2(0.125f, 0.175f), 12, 18,
                    y => Blend(ll, ll, 0f), y => 3);
            }

            var mesh = new Mesh { name = rd.name + "_Skin" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            var skinGo = new GameObject("Skin");
            skinGo.transform.SetParent(root, false);
            Matrix4x4 skinToWorld = skinGo.transform.localToWorldMatrix;
            // 정점은 root(=skin) 로컬 좌표 (rest 자세 기준)
            mesh.SetVertices(B.v);
            mesh.SetNormals(B.n);
            mesh.subMeshCount = B.tris.Length;
            for (int i = 0; i < B.tris.Length; i++) mesh.SetTriangles(B.tris[i], i);
            mesh.boneWeights = B.w.ToArray();
            var bind = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++) bind[i] = bones[i].worldToLocalMatrix * skinToWorld;
            mesh.bindposes = bind;
            mesh.RecalculateBounds();

            // CPU skinning (편집기 배치 렌더링에서도 매 프레임 갱신되도록 직접 계산)
            skinGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            var smr = skinGo.AddComponent<MeshRenderer>();
            var def = skinGo.AddComponent<SkinDeformer>();
            def.Init(mesh, B.v.ToArray(), B.n.ToArray(), B.w.ToArray(), bones, bind);
            Color pants = Color.Lerp(color, new Color(0.12f, 0.12f, 0.16f), 0.65f);
            smr.sharedMaterials = new[]
            {
                Mat(color, 0.3f), Mat(pants, 0.2f), Mat(new Color(0.95f, 0.94f, 0.9f), 0.35f), Mat(new Color(0.18f, 0.17f, 0.2f), 0.4f),
            };

            // 기존 부위 renderer 끄기 (충돌체 모양·덧붙인 둥근 조각)
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r != smr) r.enabled = false;

            // 눈: 흰자 + 검은 눈동자 (머리에 붙음)
            var white = Mat(new Color(0.97f, 0.97f, 0.97f), 0.6f);
            var black = Mat(new Color(0.06f, 0.06f, 0.08f), 0.85f);
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                Deco(bones[Hd], root, new Vector3(0.09f * s, 1.44f, 0.228f), new Vector3(0.11f, 0.13f, 0.05f), white);
                Deco(bones[Hd], root, new Vector3(0.09f * s, 1.435f, 0.250f), new Vector3(0.05f, 0.065f, 0.025f), black);
            }
        }

        /// <summary>모든 피부를 현재 뼈 자세로 갱신 (편집기 배치 렌더링에서 cam.Render 전에 호출)</summary>
        public static void UpdateAll()
        {
            for (int i = SkinDeformer.All.Count - 1; i >= 0; i--)
            {
                var d = SkinDeformer.All[i];
                if (d == null) { SkinDeformer.All.RemoveAt(i); continue; }
                d.Deform();
            }
        }

        static void Deco(Transform bone, Transform root, Vector3 rootLocalPos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Eye";
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(bone, true);
            go.transform.position = root.TransformPoint(rootLocalPos);
            go.transform.rotation = root.rotation;
            Vector3 ls = bone.lossyScale;
            go.transform.localScale = new Vector3(size.x / ls.x, size.y / ls.y, size.z / ls.z);
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
    }
}

namespace RagdollFight
{
    /// <summary>선형 blend skinning (CPU). 정점·법선 = Σ wᵢ · (뼈ᵢ 현재 → rest 역변환) · rest 정점, skin 오브젝트 로컬 좌표로</summary>
    [ExecuteAlways]
    public class SkinDeformer : MonoBehaviour
    {
        public static readonly List<SkinDeformer> All = new List<SkinDeformer>();
        Mesh mesh;
        Vector3[] v0, n0, v, n;
        BoneWeight[] w;
        Transform[] bones;
        Matrix4x4[] bind, m;

        public void Init(Mesh mesh, Vector3[] verts, Vector3[] normals, BoneWeight[] weights, Transform[] bones, Matrix4x4[] bindposes)
        {
            this.mesh = mesh; v0 = verts; n0 = normals; w = weights; this.bones = bones; bind = bindposes;
            v = new Vector3[v0.Length]; n = new Vector3[n0.Length]; m = new Matrix4x4[bones.Length];
            mesh.MarkDynamic();
            All.Add(this);
        }

        void OnDestroy() => All.Remove(this);
        void LateUpdate() { if (Application.isPlaying) Deform(); }

        public void Deform()
        {
            if (mesh == null || bones == null) return;
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            for (int i = 0; i < bones.Length; i++) m[i] = toLocal * bones[i].localToWorldMatrix * bind[i];
            for (int k = 0; k < v0.Length; k++)
            {
                var bw = w[k];
                Matrix4x4 a = m[bw.boneIndex0];
                Vector3 p = a.MultiplyPoint3x4(v0[k]) * bw.weight0;
                Vector3 q = a.MultiplyVector(n0[k]) * bw.weight0;
                if (bw.weight1 > 0f)
                {
                    Matrix4x4 b = m[bw.boneIndex1];
                    p += b.MultiplyPoint3x4(v0[k]) * bw.weight1;
                    q += b.MultiplyVector(n0[k]) * bw.weight1;
                }
                v[k] = p; n[k] = q.normalized;
            }
            mesh.vertices = v;
            mesh.normals = n;
            mesh.RecalculateBounds();
        }
    }
}

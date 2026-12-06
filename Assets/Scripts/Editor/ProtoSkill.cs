using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using RagdollFight.Proto;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 실력 요소 확인용 정책 리그전: 성격이 다른 스크립트 정책끼리 싸워 승패가 정책에 따라 갈리는지,
    /// 정책을 바꾸면 경기 양상(판 종료·넘어짐·붙어 있는 시간)이 바뀌는지 측정
    /// </summary>
    public static class ProtoSkill
    {
        public interface IPolicy { string Name { get; } ProtoInput Tick(float dt); }

        public abstract class Base : IPolicy
        {
            public ProtoFighter me, opp; public float R; public System.Random rng;
            public abstract string Name { get; }
            public abstract ProtoInput Tick(float dt);
            protected float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            protected static Vector2 XZ(Vector3 v) { var r = new Vector2(v.x, v.z); return r.sqrMagnitude > 1e-6f ? r.normalized : Vector2.zero; }
            protected Vector3 My => me.Com();
            protected Vector3 Op => opp.Com();
            protected float Dist { get { var d = Op - My; d.y = 0f; return d.magnitude; } }
            protected Vector2 ToOpp => XZ(Op - My);
            protected float Edge(Vector3 p) { p.y = 0f; return R - p.magnitude; }
            protected Vector2 Out(Vector3 p) => XZ(p);
        }

        /// <summary>아무것도 안 함 (상대만 바라봄)</summary>
        public class Idle : Base
        {
            public override string Name => "idle";
            public override ProtoInput Tick(float dt) => new ProtoInput { aim = ToOpp };
        }

        /// <summary>0.2~0.6초마다 무작위 입력</summary>
        public class RandomP : Base
        {
            public override string Name => "random";
            float t; ProtoInput cur;
            public override ProtoInput Tick(float dt)
            {
                t -= dt;
                if (t <= 0f)
                {
                    t = Rand(0.2f, 0.6f);
                    float a = Rand(0f, Mathf.PI * 2f);
                    cur = new ProtoInput
                    {
                        move = rng.NextDouble() < 0.3 ? Vector2.zero : new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Rand(0.3f, 1f),
                        pitch = Rand(-0.5f, 0.5f),
                        handL = rng.NextDouble() < 0.4, handR = rng.NextDouble() < 0.4, raise = rng.NextDouble() < 0.15,
                    };
                    cur.aim = rng.NextDouble() < 0.7 ? Vector2.zero : new Vector2(Mathf.Cos(a + 1f), Mathf.Sin(a + 1f));
                }
                var o = cur; if (o.aim == Vector2.zero) o.aim = ToOpp;
                return o;
            }
        }

        /// <summary>다가가서 양손 번갈아 최대한 빨리 펀치</summary>
        public class Spam : Base
        {
            public override string Name => "spam";
            float next; bool right; float tap;
            public override ProtoInput Tick(float dt)
            {
                var i = new ProtoInput { aim = ToOpp, pitch = 0.2f, move = Dist > 0.65f ? ToOpp : Vector2.zero };
                next -= dt;
                if (next <= 0f && Dist < 1.0f) { right = !right; tap = 0.07f; next = 0.2f; }
                if (tap > 0f) { tap -= dt; if (right) i.handR = true; else i.handL = true; }
                return i;
            }
        }

        /// <summary>펀치 없이 상대를 가장자리 쪽으로 계속 몸으로 밂</summary>
        public class Push : Base
        {
            public override string Name => "push";
            public override ProtoInput Tick(float dt)
            {
                Vector2 dir = (ToOpp + Out(Op) * 0.6f).normalized;
                return new ProtoInput { aim = ToOpp, move = dir, pitch = -0.1f };
            }
        }

        /// <summary>서 있는 상대도 바로 양손으로 잡고 → 만세로 들고 → 바깥으로 걸어가 놓기</summary>
        public class Grabber : Base
        {
            public override string Name => "grab";
            float holdT, cool, releaseT;
            public override ProtoInput Tick(float dt)
            {
                var i = new ProtoInput { aim = ToOpp };
                if (releaseT > 0f) { releaseT -= dt; i.move = -Out(My); return i; }
                if (cool > 0f) { cool -= dt; i.move = Dist > 0.7f ? ToOpp : Vector2.zero; return i; }
                bool g = me.IsGripping(opp);
                if (!g)
                {
                    i.move = Dist > 0.55f ? ToOpp : Vector2.zero;
                    if (Dist < 0.95f) { i.handL = i.handR = true; holdT += dt; if (holdT > 1.2f) { holdT = 0f; cool = 0.25f; } }
                    else holdT = 0f;
                    return i;
                }
                holdT = 0f;
                i.handL = i.handR = true;
                if (me.GripCount < 2) { i.move = Dist > 0.6f ? ToOpp * 0.4f : Vector2.zero; return i; }
                i.raise = true;
                Vector2 o = Out(My);
                i.aim = o; i.move = o * 0.6f;
                if (Edge(My) < 1.2f || me.Stamina < 0.12f) { releaseT = 0.6f; }
                return i;
            }
        }

        /// <summary>
        /// 잡혔을 때 대응 확인용: 평소엔 연타(spam), 상대가 나를 잡으면 kind에 따라
        /// cgrab = 맞잡기 후 내가 들기·던지기 (Grabber 동작), flee = 경기장 중앙 쪽으로 전력 이동, duck = 몸 낮추고(pitch -1) 뒤로
        /// </summary>
        public class Counter : Base
        {
            public string kind; public override string Name => kind;
            readonly Spam spam = new Spam(); readonly Grabber grab = new Grabber();
            bool countering;
            public override ProtoInput Tick(float dt)
            {
                foreach (var b in new Base[] { spam, grab }) { b.me = me; b.opp = opp; b.R = R; b.rng = rng; }
                bool grabbed = opp.IsGripping(me);
                if (kind == "cgrab")
                {
                    if (grabbed || me.IsGripping(opp)) countering = true;
                    else if (countering && !grabbed && !me.IsGripping(opp)) countering = false;
                    return countering ? grab.Tick(dt) : spam.Tick(dt);
                }
                if (!grabbed) return spam.Tick(dt);
                var i = new ProtoInput { aim = ToOpp };
                Vector2 home = XZ(-My);
                if (kind == "flee") i.move = home;
                else { i.move = home * 0.7f; i.pitch = -1f; }
                return i;
            }
        }

        /// <summary>기존 룰 봇</summary>
        public class Fsm : IPolicy
        {
            public ProtoBot bot; public string Name => bot.punchIntervalMin < 0.2f ? "fsmfast" : "fsm";
            public ProtoInput Tick(float dt) => bot.Tick(dt);
        }

        public static string[] Names = { "idle", "random", "spam", "push", "grab", "fsm" };

        static IPolicy Make(string n, ProtoFighter me, ProtoFighter opp, float R, int seed)
        {
            if (n == "fsm") return new Fsm { bot = new ProtoBot(me, opp, Vector3.zero, R, seed) };
            // fsmfast: 룰 봇 + 연타 속도 (잡혀도 계속 때리고, 상대가 KO되면 잡아 나르기)
            if (n == "fsmfast") return new Fsm { bot = new ProtoBot(me, opp, Vector3.zero, R, seed) { punchIntervalMin = 0.15f, punchIntervalMax = 0.25f } };
            Base p = n == "cgrab" || n == "flee" || n == "duck" ? new Counter { kind = n } : n switch { "idle" => new Idle(), "random" => new RandomP(), "spam" => new Spam(), "push" => new Push(), _ => new Grabber() };
            p.me = me; p.opp = opp; p.R = R; p.rng = new System.Random(seed);
            return p;
        }

        public struct Result { public bool bothOut; public int winner; public float time; public int koA, koB, fallA, fallB; public float contact, dist; public int punchesA, punchesB; }

        /// <summary>한 판: 반지름 R 경기장, 최대 seconds. winner 0 = A, 1 = B, -1 = 무승부 (시간 종료·동시 낙하)</summary>
        public static Result Play(Func<Vector3, Quaternion, (Ragdoll, ProtoFighter)> make, Action<ProtoFighter[]> step,
                                  string pa, string pb, int seed, float R, float seconds, float dt)
        {
            var (ra, a) = make(new Vector3(-0.9f, 0.02f, 0f), Quaternion.Euler(0f, 90f, 0f));
            var (rb, b) = make(new Vector3(0.9f, 0.02f, 0f), Quaternion.Euler(0f, -90f, 0f));
            a.Opponent = b; b.Opponent = a;
            var A = Make(pa, a, b, R, seed * 2 + 1); var B = Make(pb, b, a, R, seed * 2 + 2);
            int steps = Mathf.RoundToInt(seconds / dt); var r = new Result { winner = -1, time = seconds };
            float contactT = 0f, distSum = 0f; int n = 0;
            bool outA = false, outB = false;
            for (int s = 0; s < steps; s++)
            {
                a.Input = A.Tick(dt); b.Input = B.Tick(dt);
                step(new[] { a, b });
                var d = b.Com() - a.Com(); d.y = 0f;
                distSum += d.magnitude; n++; if (d.magnitude < 0.75f) contactT += dt;
                outA |= ra[Part.Hips].position.y < -1.5f; outB |= rb[Part.Hips].position.y < -1.5f;
                if (outA || outB)
                {
                    for (int k = 0; k < 100; k++) step(new[] { a, b });
                    outA |= ra[Part.Hips].position.y < -1.5f; outB |= rb[Part.Hips].position.y < -1.5f;
                    r.time = s * dt; r.bothOut = outA && outB; r.winner = r.bothOut ? -1 : outB ? 0 : 1;
                    break;
                }
            }
            r.koA = a.KoCount; r.koB = b.KoCount; r.fallA = a.FallCount; r.fallB = b.FallCount;
            r.punchesA = a.PunchCount; r.punchesB = b.PunchCount;
            r.contact = contactT / Mathf.Max(r.time, 0.01f); r.dist = distSum / Mathf.Max(n, 1);
            return r;
        }

        /// <summary>리그전: 정책 쌍마다 games판 (홀수 판은 자리 바꿈). log에 승패 행렬·쌍별 양상</summary>
        public static void League(Func<Vector3, Quaternion, (Ragdoll, ProtoFighter)> make, Action<ProtoFighter[]> step,
                                  Action<Transform> newArena, Action cleanup, Action<string> log, int games, float R, float seconds, float dt)
        {
            int P = Names.Length;
            var w = new int[P, P]; var dr = new int[P, P];
            var pairInfo = new StringBuilder();
            float totT = 0f; int totEnd = 0, totFall = 0, totKO = 0;
            for (int i = 0; i < P; i++)
                for (int j = i; j < P; j++)
                {
                    float t = 0f, contact = 0f, dist = 0f; int ends = 0, falls = 0, kos = 0, pun = 0, both = 0, koI = 0, koJ = 0;
                    for (int g = 0; g < games; g++)
                    {
                        bool swap = (g & 1) == 1;
                        string pa = swap ? Names[j] : Names[i], pb = swap ? Names[i] : Names[j];
                        newArena(null);
                        var r = Play(make, step, pa, pb, 1000 + g, R, seconds, dt);
                        cleanup();
                        int wi = r.winner < 0 ? -1 : ((r.winner == 0) != swap ? i : j);
                        int li = wi == i ? j : i;
                        if (wi < 0) { dr[i, j]++; if (i != j) dr[j, i]++; }
                        else if (i != j) w[wi, li]++;
                        else w[i, i]++;
                        t += r.time; contact += r.contact * r.time; dist += r.dist * r.time;
                        if (r.winner >= 0 || r.time < seconds - 0.01f) ends++;
                        if (r.bothOut) both++;
                        falls += r.fallA + r.fallB; kos += r.koA + r.koB; koI += swap ? r.koB : r.koA; koJ += swap ? r.koA : r.koB; pun += r.punchesA + r.punchesB;
                    }
                    totT += t; totEnd += ends; totFall += falls; totKO += kos;
                    pairInfo.Append($"\n  {Names[i]}-{Names[j]}: wins {w[i, j]}-{(i == j ? 0 : w[j, i])} draw {dr[i, j]} (bothOut {both}) | ended {ends}/{games} meanLen {t / games:F1}s | KO taken {Names[i]} {koI} / {Names[j]} {koJ} | perMin falls {falls / (t / 60f):F1} KO {kos / (t / 60f):F1} punches {pun / (t / 60f):F0} | contact {100f * contact / t:F0}% meanDist {dist / t:F2}m");
                }
            var sb = new StringBuilder($"skill league ({games} games/pair, R={R}, {seconds}s): row wins vs column (W-L-D)\n        ");
            foreach (var nm in Names) sb.Append(nm.PadLeft(10));
            sb.Append("     score");
            for (int i = 0; i < P; i++)
            {
                sb.Append("\n  " + Names[i].PadRight(6));
                float score = 0f; int cnt = 0;
                for (int j = 0; j < P; j++)
                {
                    if (i == j) { sb.Append("-".PadLeft(10)); continue; }
                    int W = w[i, j], L = w[j, i], D = dr[i, j];
                    sb.Append($"{W}-{L}-{D}".PadLeft(10));
                    score += W + 0.5f * D; cnt += W + L + D;
                }
                sb.Append($"{(cnt > 0 ? score / cnt : 0f):F2}".PadLeft(10));
            }
            sb.Append($"\n  total: ended {totEnd}, perMin falls {totFall / (totT / 60f):F1} KO {totKO / (totT / 60f):F1}");
            sb.Append(pairInfo);
            log(sb.ToString());
        }
    }
}

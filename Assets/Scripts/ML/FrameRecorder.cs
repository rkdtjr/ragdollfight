using System.IO;
using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 정성평가용 녹화: 메인 카메라 화면을 일정 물리 스텝마다 PNG로 저장한다 (-recordDir 로 켠다).
    /// 경기장 하나(-arenas 1)를 가까이서 비스듬히 내려다보게 카메라를 옮긴다.
    /// </summary>
    public class FrameRecorder : MonoBehaviour
    {
        public string dir;
        public int everySteps = 4;      // 0.01초 스텝 기준 4 = 25fps
        public int maxFrames = 625;
        public int width = 960, height = 540;
        public bool quitWhenDone;

        Camera cam;
        RenderTexture rt;
        Texture2D tex;
        int step, saved;

        void Start()
        {
            Directory.CreateDirectory(dir);
            cam = Camera.main;
            if (cam == null) { enabled = false; return; }
            cam.transform.position = new Vector3(0f, 5.5f, -6.5f);
            cam.transform.LookAt(new Vector3(0f, 0.5f, 0f));
            cam.fieldOfView = 42f;
            cam.backgroundColor = new Color(0.14f, 0.16f, 0.20f);
            rt = new RenderTexture(width, height, 24) { antiAliasing = 4 };
            tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        }

        void FixedUpdate()
        {
            if (saved >= maxFrames) { if (quitWhenDone) Application.Quit(0); return; }
            if (step++ % everySteps != 0) return;
            RagdollSkin.UpdateAll();
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = prev;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(dir, $"f{saved:D4}.png"), tex.EncodeToPNG());
            saved++;
        }
    }
}

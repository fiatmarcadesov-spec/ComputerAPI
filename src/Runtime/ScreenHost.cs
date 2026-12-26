using System;
using System.Collections.Generic;
using UnityEngine;
using MSCLoader;
using HutongGames.PlayMaker;

namespace ComputerAPI
{
    /// <summary>
    /// Attaches directly to COMPUTER/SYSTEM/Camera (Layer 14 "GUI", orthographicSize 8.5, 640x480 386_video).
    /// Supports Framebuffer (Texture2D), IMGUI (RenderTexture), and NativeScene modes.
    /// </summary>
    internal sealed class ScreenHost : IVirtualScreen, IDisposable
    {
        private const int GuiLayer = 14;
        private const float DefaultOrthoSize = 8.5f;
        private const float ScreenAspect = 640f / 480f;
        private const float QuadLocalZ = 2.0f; // In front of POS (z = 11.39), inside camera [0.1, 22]

        public int Width { get; private set; }
        public int Height { get; private set; }
        public OSRenderMode RenderMode { get; private set; }
        public Framebuffer Framebuffer { get; private set; }
        public RenderTexture RenderTexture { get; private set; }
        public Transform SceneRoot { get; private set; }
        public float WorldWidth { get; private set; }
        public float WorldHeight { get; private set; }

        public bool IsAttached => _screenRoot != null && _systemCamera != null;
        public Camera SystemCamera => _systemCamera;

        private Transform _systemTransform;
        private Camera _systemCamera;
        private GameObject _screenRoot;
        private GameObject _backdropQuad;
        private Material _backdropMaterial;
        private GameObject _quad;
        private Material _quadMaterial;
        private GameObject _sceneRootGo;
        private Framebuffer _panicBuffer;
        private bool _pointFilter = true;
        private float _inset;

        private readonly List<RendererState> _hiddenPosRenderers = new List<RendererState>();
        private PlayMakerFSM _posTyperFsm;
        private bool _posSuspended;
        private bool _prevTyperEnabled;

        private struct RendererState
        {
            public Renderer Renderer;
            public bool WasEnabled;
        }

        public ScreenHost()
        {
            Width = 640;
            Height = 480;
            WorldHeight = DefaultOrthoSize * 2f;
            WorldWidth = WorldHeight * ScreenAspect;
        }

        /// <summary>
        /// Directly resolves COMPUTER/SYSTEM and COMPUTER/SYSTEM/Camera from the known MWC hierarchy.
        /// </summary>
        public bool TryAttach()
        {
            if (IsAttached) return true;

            GameObject computerGo = GameObject.Find("COMPUTER");
            if (computerGo == null) return false;

            Transform sys = computerGo.transform.Find("SYSTEM");
            if (sys == null) return false;

            Transform camTr = sys.Find("Camera");
            if (camTr == null) return false;

            Camera cam = camTr.GetComponent<Camera>();
            if (cam == null) return false;

            _systemTransform = sys;
            _systemCamera = cam;

            float ortho = cam.orthographicSize > 0.01f ? cam.orthographicSize : DefaultOrthoSize;
            WorldHeight = ortho * 2f;
            WorldWidth = WorldHeight * ScreenAspect;

            _screenRoot = new GameObject("ComputerAPI_Screen");
            _screenRoot.layer = GuiLayer;
            _screenRoot.transform.SetParent(_systemTransform, false);
            _screenRoot.transform.localPosition = new Vector3(0f, 0f, QuadLocalZ);
            _screenRoot.transform.localRotation = Quaternion.identity;
            _screenRoot.transform.localScale = Vector3.one;
            _screenRoot.SetActive(false);

            _quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quad.name = "ComputerAPI_Quad";
            _quad.layer = GuiLayer;
            Collider col = _quad.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            _quad.transform.SetParent(_screenRoot.transform, false);
            _quad.transform.localPosition = Vector3.zero;
            _quad.transform.localRotation = Quaternion.identity;

            Shader shader = Shader.Find("Unlit/Texture");
            if (shader == null)
            {
                ModConsole.Warning("[ComputerAPI] Shader 'Unlit/Texture' not found, falling back to 'Sprites/Default'.");
                shader = Shader.Find("Sprites/Default");
            }
            _quadMaterial = new Material(shader);
            MeshRenderer mr = _quad.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.material = _quadMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.useLightProbes = false;
            }

            // Full-bleed black backdrop behind the inset quad so CRT inset never leaks POS text around the edges.
            _backdropQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _backdropQuad.name = "ComputerAPI_Backdrop";
            _backdropQuad.layer = GuiLayer;
            Collider bcol = _backdropQuad.GetComponent<Collider>();
            if (bcol != null) UnityEngine.Object.Destroy(bcol);
            _backdropQuad.transform.SetParent(_screenRoot.transform, false);
            _backdropQuad.transform.localPosition = new Vector3(0f, 0f, 0.05f);
            _backdropQuad.transform.localRotation = Quaternion.identity;
            _backdropQuad.transform.localScale = new Vector3(WorldWidth, WorldHeight, 1f);
            Shader backShader = Shader.Find("Unlit/Color");
            if (backShader == null) backShader = shader;
            _backdropMaterial = new Material(backShader);
            _backdropMaterial.color = Color.black;
            MeshRenderer bmr = _backdropQuad.GetComponent<MeshRenderer>();
            if (bmr != null)
            {
                bmr.material = _backdropMaterial;
                bmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                bmr.receiveShadows = false;
                bmr.useLightProbes = false;
            }

            _sceneRootGo = new GameObject("ComputerAPI_SceneRoot");
            _sceneRootGo.layer = GuiLayer;
            _sceneRootGo.transform.SetParent(_screenRoot.transform, false);
            _sceneRootGo.transform.localPosition = new Vector3(0f, 0f, -0.1f);
            _sceneRootGo.transform.localRotation = Quaternion.identity;
            _sceneRootGo.transform.localScale = Vector3.one;
            _sceneRootGo.SetActive(false);
            SceneRoot = _sceneRootGo.transform;

            ApplyInset(_inset);
            ModConsole.Print("[ComputerAPI] Attached natively to COMPUTER/SYSTEM/Camera (layer 14, " +
                             WorldWidth.ToString("F2") + "x" + WorldHeight.ToString("F2") + ").");
            return true;
        }

        public void ApplyInset(float inset)
        {
            _inset = Mathf.Clamp(inset, 0f, 0.2f);
            float scale = 1f - _inset * 2f;
            if (_quad != null)
            {
                _quad.transform.localScale = new Vector3(WorldWidth * scale, WorldHeight * scale, 1f);
            }
            if (_sceneRootGo != null)
            {
                _sceneRootGo.transform.localScale = new Vector3(scale, scale, 1f);
            }
        }

        public void ConfigureForOS(OSManifest manifest)
        {
            if (!TryAttach())
            {
                throw new InvalidOperationException("COMPUTER/SYSTEM/Camera not found in scene.");
            }

            RenderMode = manifest.RenderMode;
            _pointFilter = manifest.PointFilter;
            Width = manifest.Width;
            Height = manifest.Height;

            ReleaseBuffers();
            ClearSceneRoot();

            if (RenderMode == OSRenderMode.Framebuffer)
            {
                Framebuffer = new Framebuffer(Width, Height, _pointFilter);
                Framebuffer.Clear(new Color32(0, 0, 0, 255));
                Framebuffer.Present();
                _quad.SetActive(true);
                _quadMaterial.mainTexture = Framebuffer.Texture;
                _sceneRootGo.SetActive(false);
            }
            else if (RenderMode == OSRenderMode.IMGUI)
            {
                CreateRenderTexture(Width, Height, _pointFilter);
                _quad.SetActive(true);
                _quadMaterial.mainTexture = RenderTexture;
                _sceneRootGo.SetActive(false);
            }
            else // NativeScene
            {
                _quad.SetActive(false);
                _sceneRootGo.SetActive(true);
            }

            _screenRoot.SetActive(true);
        }

        public void ShowPanicScreen(string osId, Exception ex)
        {
            if (!TryAttach()) return;

            SetPosSuspended(true);
            ClearSceneRoot();
            _sceneRootGo.SetActive(false);
            _quad.SetActive(true);

            if (_panicBuffer == null)
            {
                _panicBuffer = new Framebuffer(640, 480, true);
            }

            Color32 blue = new Color32(0, 0, 170, 255);
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 gray = new Color32(192, 192, 192, 255);

            _panicBuffer.Clear(blue);
            _panicBuffer.FillRect(220, 40, 200, 24, gray);
            _panicBuffer.DrawText(252, 48, "KERNEL PANIC", blue, 1);

            _panicBuffer.DrawText(24, 96, "Virtual OS '" + (osId ?? "?") + "' crashed.", white, 1);
            _panicBuffer.DrawText(24, 118, "Error: " + TrimLine(ex != null ? ex.GetType().Name : "Unknown", 68), white, 1);

            string msg = ex != null && ex.Message != null ? ex.Message.Replace('\r', ' ').Replace('\n', ' ') : string.Empty;
            int y = 148;
            for (int i = 0; i < msg.Length && y < 380; i += 72)
            {
                int len = Math.Min(72, msg.Length - i);
                _panicBuffer.DrawText(24, y, msg.Substring(i, len), white, 1);
                y += 14;
            }

            _panicBuffer.DrawText(24, 424, "Press ENTER or ESC to return to DOS.", gray, 1);
            _panicBuffer.Present();

            _quadMaterial.mainTexture = _panicBuffer.Texture;
            _screenRoot.SetActive(true);
        }

        private static string TrimLine(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max);
        }

        public void SetPosSuspended(bool suspended)
        {
            if (suspended == _posSuspended) return;
            _posSuspended = suspended;

            if (suspended)
            {
                _hiddenPosRenderers.Clear();
                if (_systemTransform == null) return;

                Transform pos = _systemTransform.Find("POS");
                if (pos != null)
                {
                    Renderer[] rends = pos.GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < rends.Length; i++)
                    {
                        Renderer r = rends[i];
                        if (r == null) continue;
                        _hiddenPosRenderers.Add(new RendererState { Renderer = r, WasEnabled = r.enabled });
                        r.enabled = false;
                    }

                    Transform cmdTr = pos.Find("Command");
                    if (cmdTr != null)
                    {
                        PlayMakerFSM[] fsms = cmdTr.GetComponents<PlayMakerFSM>();
                        for (int i = 0; i < fsms.Length; i++)
                        {
                            if (fsms[i].FsmName == "Typer")
                            {
                                _posTyperFsm = fsms[i];
                                _prevTyperEnabled = _posTyperFsm.enabled;
                                _posTyperFsm.enabled = false;
                                break;
                            }
                        }
                    }
                }

                // Also hide TELEBBS renderers so they cannot bleed through via GUI/Text Shader
                Transform bbs = _systemTransform.Find("TELEBBS");
                if (bbs != null)
                {
                    Renderer[] bbsRends = bbs.GetComponentsInChildren<Renderer>(true);
                    for (int i = 0; i < bbsRends.Length; i++)
                    {
                        Renderer r = bbsRends[i];
                        if (r == null) continue;
                        _hiddenPosRenderers.Add(new RendererState { Renderer = r, WasEnabled = r.enabled });
                        r.enabled = false;
                    }
                }
            }
            else
            {
                for (int i = 0; i < _hiddenPosRenderers.Count; i++)
                {
                    RendererState st = _hiddenPosRenderers[i];
                    if (st.Renderer != null)
                    {
                        st.Renderer.enabled = st.WasEnabled;
                    }
                }
                _hiddenPosRenderers.Clear();

                if (_posTyperFsm != null)
                {
                    _posTyperFsm.enabled = _prevTyperEnabled;
                    _posTyperFsm = null;
                }
            }
        }

        public void Hide()
        {
            SetPosSuspended(false);
            if (_screenRoot != null)
            {
                _screenRoot.SetActive(false);
            }
            ClearSceneRoot();
            ReleaseBuffers();
        }

        public void Resize(int width, int height, bool pointFilter)
        {
            if (width < 64) width = 64;
            if (height < 64) height = 64;
            Width = width;
            Height = height;
            _pointFilter = pointFilter;

            if (RenderMode == OSRenderMode.Framebuffer && Framebuffer != null)
            {
                Framebuffer.Resize(width, height, pointFilter);
                if (_quadMaterial != null) _quadMaterial.mainTexture = Framebuffer.Texture;
            }
            else if (RenderMode == OSRenderMode.IMGUI)
            {
                CreateRenderTexture(width, height, pointFilter);
                if (_quadMaterial != null) _quadMaterial.mainTexture = RenderTexture;
            }
        }

        private void CreateRenderTexture(int width, int height, bool pointFilter)
        {
            if (RenderTexture != null)
            {
                RenderTexture.Release();
                UnityEngine.Object.Destroy(RenderTexture);
            }
            RenderTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            RenderTexture.filterMode = pointFilter ? FilterMode.Point : FilterMode.Bilinear;
            RenderTexture.wrapMode = TextureWrapMode.Clamp;
            RenderTexture.Create();
        }

        private void ClearSceneRoot()
        {
            if (_sceneRootGo == null) return;
            for (int i = _sceneRootGo.transform.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(_sceneRootGo.transform.GetChild(i).gameObject);
            }
        }

        private void ReleaseBuffers()
        {
            if (Framebuffer != null)
            {
                Framebuffer.Dispose();
                Framebuffer = null;
            }
            if (RenderTexture != null)
            {
                RenderTexture.Release();
                UnityEngine.Object.Destroy(RenderTexture);
                RenderTexture = null;
            }
        }

        public void Dispose()
        {
            Hide();
            if (_panicBuffer != null)
            {
                _panicBuffer.Dispose();
                _panicBuffer = null;
            }
            if (_quadMaterial != null)
            {
                UnityEngine.Object.Destroy(_quadMaterial);
                _quadMaterial = null;
            }
            if (_backdropMaterial != null)
            {
                UnityEngine.Object.Destroy(_backdropMaterial);
                _backdropMaterial = null;
            }
            if (_screenRoot != null)
            {
                UnityEngine.Object.Destroy(_screenRoot);
                _screenRoot = null;
            }
        }
    }
}

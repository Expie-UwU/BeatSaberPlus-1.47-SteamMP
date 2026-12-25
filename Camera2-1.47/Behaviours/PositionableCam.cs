using Camera2.HarmonyPatches;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Camera2.Behaviours {
	class PositionableCam : MonoBehaviour, IPointerDownHandler, IPointerEnterHandler, IPointerExitHandler {
		private static readonly int MainTex = Shader.PropertyToID("_MainTex");
		private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
		private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

		public Cam2 cam { get; private set; }

		private GameObject camOrigin;
		private GameObject camPreview;
		private Material viewMaterial;

		private static Material hoverMaterial;
		private static Material normalMaterial;

		private MeshRenderer renderer;

		private static Shader GetURPUnlitShader()
			=> Shader.Find("Universal Render Pipeline/Unlit")
			?? Shader.Find("Custom/SimpleLit")
			?? Shader.Find("Sprites/Default")
			?? Shader.Find("Unlit/Color");

		private static void SetMatColor(Material mat, Color col) {
			if(mat == null)
				return;
			mat.color = col;
			if(mat.HasProperty(BaseColor))
				mat.SetColor(BaseColor, col);
		}

		public void Awake() {
			var urpShader = GetURPUnlitShader();
			if(hoverMaterial == null) {
				var hoverShader = urpShader ?? Plugin.Shader_VolumetricBlit;
				if(hoverShader != null) {
					hoverMaterial = new Material(hoverShader);
					SetMatColor(hoverMaterial, new Color(0.15f, 0.95f, 1.0f, 0.95f));
				}
			}

			if(normalMaterial == null) {
				if(urpShader != null) {
					normalMaterial = new Material(urpShader);
				} else {
					var shockMat = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m != null && m.name == "MenuShockwave");
					normalMaterial = shockMat != null ? new Material(shockMat) : null;
				}
				if(normalMaterial != null)
					SetMatColor(normalMaterial, new Color(1.0f, 0.95f, 0.65f, 0.75f));
			}

			DontDestroyOnLoad(gameObject);

			camOrigin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
			camOrigin.transform.parent = transform;

			camOrigin.transform.localScale = new Vector3(0.08f, 0.08f, 0.2f);
			camOrigin.transform.localPosition = new Vector3(0, 0, -(camOrigin.transform.localScale.x * .3f));
			camOrigin.transform.localEulerAngles = new Vector3(90f, 0, 0);

			renderer = camOrigin.GetComponent<MeshRenderer>();
			if(normalMaterial != null)
				renderer.material = normalMaterial;

			camPreview = GameObject.CreatePrimitive(PrimitiveType.Quad);
			Destroy(camPreview.GetComponent<Collider>());
			camPreview.transform.parent = transform;

			var previewShader = urpShader
				?? ((Plugin.Shader_VolumetricBlit != null && Plugin.Shader_VolumetricBlit.isSupported)
					? Plugin.Shader_VolumetricBlit
					: null);
			if(previewShader != null) {
				viewMaterial = new Material(previewShader);
				SetMatColor(viewMaterial, Color.white);
				camPreview.GetComponent<MeshRenderer>().material = viewMaterial;
			}
		}

		public void SetSource(Cam2 cam) {
			this.cam = cam;

			if(viewMaterial != null) {
				if(viewMaterial.HasProperty(MainTex))
					viewMaterial.SetTexture(MainTex, cam.renderTexture);
				if(viewMaterial.HasProperty(BaseMap))
					viewMaterial.SetTexture(BaseMap, cam.renderTexture);
			}
			SetPreviewPositionAndSize();
		}

		public void SetPreviewPositionAndSize(bool small = true) {
			var size = small ? cam.settings.previewScreenSize : Math.Min(cam.settings.previewScreenSize * 2f, 4);

			if(cam.UCamera.aspect > 1f) {
				camPreview.transform.localScale = new Vector3(size, size / cam.UCamera.aspect, 0.001f);
			} else {
				camPreview.transform.localScale = new Vector3(size * cam.UCamera.aspect, size, 0.001f);
			}

			if(cam.settings.worldCamUnderScreen) {
				camOrigin.transform.localScale = new Vector3(0.08f, 0.08f, 0.2f);
			} else {
				camOrigin.transform.localScale = new Vector3(0.04f, 0.05f, 0.1f);
			}

			camPreview.transform.localPosition = new Vector3(
				0, 
				cam.settings.worldCamUnderScreen ? 0.15f + (camPreview.transform.localScale.y / 2f) : 0, 
				camOrigin.transform.localPosition.z / 2
			);
		}

		public void OnPointerDown(PointerEventData eventData) {
			if(!(eventData?.currentInputModule is VRUIControls.VRInputModule) && !HookFPFCToggle.isInFPFC)
				return;

			CamPositioner.BeingDragCamera(cam);
		}

		public void OnPointerEnter(PointerEventData eventData) {
			if(renderer != null && hoverMaterial != null)
				renderer.material = hoverMaterial;
		}

		public void OnPointerExit(PointerEventData eventData) {
			if(renderer != null && normalMaterial != null)
				renderer.material = normalMaterial;
		}

		private void OnDestroy() {
			if(viewMaterial != null) {
				Destroy(viewMaterial);
				viewMaterial = null;
			}
		}
	}
}

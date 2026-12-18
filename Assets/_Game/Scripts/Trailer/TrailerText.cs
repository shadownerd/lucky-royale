using TMPro;
using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// World-space text and flat quads for the staged shots, made the way Game.Client.LootView
    /// makes its chest prompt and cash figures (bold TextMeshPro with a dark outline; quads in the
    /// CircleWall material, tinted through a property block).
    /// </summary>
    public static class TrailerText
    {
        public static readonly Color Gold = new Color32(0xF5, 0xC6, 0x3D, 0xFF);
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static Material s_Flat;

        public static TMP_Text Label(Transform parent, string text, float size, Color color)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<TextMeshPro>();
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Bottom;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.rectTransform.pivot = new Vector2(0.5f, 0f);
            label.rectTransform.sizeDelta = new Vector2(8f, 2f);
            label.outlineColor = new Color32(0x10, 0x14, 0x1A, 0xFF);
            label.outlineWidth = 0.25f;
            return label;
        }

        public static Transform Quad(Transform parent, Color color, int order)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            var renderer = go.GetComponent<MeshRenderer>();
            if (s_Flat == null) s_Flat = Resources.Load<Material>("CircleWall");
            if (s_Flat != null) renderer.sharedMaterial = s_Flat;
            renderer.sortingOrder = order;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var block = new MaterialPropertyBlock();
            block.SetColor(ColorId, color);
            renderer.SetPropertyBlock(block);
            return go.transform;
        }

        /// <summary>A figure that rises 1.4 m over 1.6 s and fades out over the last part, facing the camera.</summary>
        public static void Popup(Vector3 position, string text, float size, Color color)
        {
            var go = new GameObject("CashPopup");
            go.transform.position = position;
            var popup = go.AddComponent<TrailerPopup>();
            popup.Text = Label(go.transform, text, size, color);
        }
    }

    public sealed class TrailerPopup : MonoBehaviour
    {
        public TMP_Text Text;
        private float _age;
        private Vector3 _from;

        private void Start() => _from = transform.position;

        private void LateUpdate()
        {
            _age += Time.deltaTime;
            var t = Mathf.Clamp01(_age / 1.6f);
            transform.position = _from + Vector3.up * (1.4f * (1f - (1f - t) * (1f - t)));
            var camera = Camera.main;
            if (camera != null) transform.rotation = camera.transform.rotation;
            if (Text != null) Text.alpha = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            if (t >= 1f) Destroy(gameObject);
        }
    }
}

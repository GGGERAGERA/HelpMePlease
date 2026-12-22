#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace Subject42.DebugLabs
{
    // Scene-only presentation. CharacterMovement2D owns input and physics as in the main game.
    public sealed class Workshop42View : MonoBehaviour
    {
        [System.Serializable]
        private struct Loop
        {
            public SpriteRenderer target;
            public Sprite[] frames;
            [Min(1)] public int fps;

            public void Sample(float time)
            {
                var frame = frames[Mathf.FloorToInt(time * fps) % frames.Length];
                if (target.sprite != frame) target.sprite = frame;
            }
        }

        [SerializeField] private Camera roomCamera;
        [SerializeField] private SpriteRenderer shell;
        [SerializeField] private SpriteRenderer hero;
        [SerializeField] private Loop[] loops;
        [SerializeField] private SpriteRenderer airlock;
        [SerializeField] private SpriteRenderer cat;
        [SerializeField] private Sprite[] sleeping, waking;
        [SerializeField] private SpriteRenderer heart;
        [SerializeField] private float greetingDistance = 2.1f;

        private Vector3 heartRest;
        private bool nearby;
        private float wakePose, greetingTime;

        private void Awake()
        {
            // Vika sorts at her feet against the stool and table on the same sorting order.
            roomCamera.transparencySortMode = TransparencySortMode.CustomAxis;
            roomCamera.transparencySortAxis = Vector3.up;
            heartRest = heart.transform.localPosition;
        }

        private void LateUpdate()
        {
            float time = Time.timeSinceLevelLoad;
            foreach (var loop in loops) loop.Sample(time);
            Vector2 feet = hero.transform.position;
            FrameRooms(feet.x);
            UpdateCat(feet);

            Vector2 gate = airlock.transform.position;
            float proximity = 1f - Mathf.InverseLerp(.6f, 2.4f, Vector2.Distance(feet, gate));
            airlock.color = new Color(1f, 1f, 1f, proximity * (.82f + .18f * Mathf.Cos(6f * time)));
            hero.color = Color.Lerp(new Color(1f, .94f, .86f), new Color(.83f, .97f, 1f),
                Mathf.InverseLerp(gate.x - 1f, gate.x + 1f, feet.x));
        }

        private void FrameRooms(float x)
        {
            // Show both rooms at 16:9. In a narrow Game View follow only along the passage.
            var bounds = shell.bounds;
            float aspect = roomCamera.aspect;
            float size = bounds.extents.y * Mathf.Max(1f, 1f / aspect);
            roomCamera.orthographicSize = size;
            float limit = Mathf.Max(0f, bounds.extents.x - size * aspect);
            var center = bounds.center;
            float ppu = shell.sprite.pixelsPerUnit;
            center.x += Mathf.Clamp(Mathf.Round((x - center.x) * ppu) / ppu, -limit, limit);
            center.z = roomCamera.transform.position.z;
            roomCamera.transform.position = center;
        }

        private void UpdateCat(Vector2 feet)
        {
            // Different enter/leave distances keep the cat calm when walking along the edge of the rug.
            float distance = Vector2.Distance(feet, cat.transform.position);
            bool greet = distance < greetingDistance + (nearby ? .35f : 0f);
            if (greet && !nearby) greetingTime = 0f;
            nearby = greet;
            greetingTime += Time.deltaTime;
            wakePose = Mathf.MoveTowards(wakePose, greet ? waking.Length : 0f, Time.deltaTime / .12f);
            int pose = Mathf.CeilToInt(wakePose);
            if (pose == waking.Length && greetingTime % 3.2f > 3.04f) pose--;
            cat.sprite = pose > 0 ? waking[pose - 1] :
                sleeping[Mathf.FloorToInt(Time.timeSinceLevelLoad / .32f) % sleeping.Length];

            float progress = (greetingTime - .38f) / 1.2f;
            heart.enabled = greet && progress > 0f && progress < 1f;
            if (!heart.enabled) return;
            float pixels = Mathf.Round(9f * progress);
            heart.transform.localPosition = heartRest + Vector3.up * (pixels / heart.sprite.pixelsPerUnit);
            heart.color = new Color(1f, 1f, 1f, Mathf.Clamp01((1f - progress) * 4f));
        }
    }
}
#endif

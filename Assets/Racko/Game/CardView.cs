using UnityEngine;

namespace Racko.Game
{
    /// <summary>
    /// One card on the table, and how it moves. The table only ever says where a card should be (<see cref="TPos"/>,
    /// <see cref="TRot"/>, <see cref="TScale"/>); the card gets there on springs that overshoot a little, so every move
    /// has some bounce. On top of that, like the cards in Ultra Puck's card screen and in Balatro:
    ///   - it leans into its motion (a card flung right tips and turns right, then swings back as it stops),
    ///   - a hovered card lifts, grows and tilts towards the mouse, and the glare slides across it,
    ///   - cards at rest sway gently, each to its own rhythm,
    ///   - <see cref="Juice"/> gives it a kick (a pop in size and a wobble) when something happens to it.
    /// Flipping is just a target turn of 180 degrees, so it flips with the same springy feel.
    /// </summary>
    internal sealed class CardView
    {
        public const float W = 1.8f, H = 2.5f;

        public int Value;
        public Transform Root, Tilt, Shadow;
        public Material FaceMat, BackMat, ShadowMat;
        public TextMesh Big, CornerA, CornerB;

        // where it is
        public Vector3 Pos, PosVel, Rot, RotVel;
        public float Scale = 1f, ScaleVel;
        // where it wants to be
        public Vector3 TPos, TRot;
        public float TScale = 1f;
        /// <summary>Sways at rest (in a rack) rather than sitting dead still (on a pile).</summary>
        public bool Sway;
        /// <summary>How hard it leans into its motion (less for the small cards across the table).</summary>
        public float Lean = 1f;
        /// <summary>Its own rhythm for swaying.</summary>
        public float Phase;
        public float Glow, TGlow;
        /// <summary>Dealing: stays on the deck until this time.</summary>
        public float ReleaseAt;
        public bool Released = true;

        public bool Visible
        {
            get { return Root.gameObject.activeSelf; }
            set { if (Root.gameObject.activeSelf != value) { Root.gameObject.SetActive(value); Shadow.gameObject.SetActive(value); } }
        }

        /// <summary>Puts it somewhere at once (no animation).</summary>
        public void Snap(Vector3 pos, Vector3 rot, float scale)
        {
            Pos = TPos = pos; Rot = TRot = rot; Scale = TScale = scale;
            PosVel = RotVel = Vector3.zero; ScaleVel = 0f;
        }

        /// <summary>A kick: it pops bigger and wobbles, then springs back. 1 is a good thump.</summary>
        public void Juice(float amount = 1f)
        {
            ScaleVel += 3.2f * amount;
            RotVel.z += (Random.value < 0.5f ? -1f : 1f) * (160f + 80f * Random.value) * amount;
            RotVel.x += (Random.value - 0.5f) * 120f * amount;
        }

        public void Step(float dt, float time)
        {
            // position: a stiff spring that overshoots a touch
            // a card going somewhere further off rises on the way and comes down at the end, so it passes over the
            // cards lying on the table instead of slicing through them
            var far = new Vector2(TPos.x - Pos.x, TPos.y - Pos.y).magnitude;
            var goal = TPos;
            goal.z -= Mathf.Clamp(far * 0.45f, 0f, 2.2f);
            PosVel += (goal - Pos) * (150f * dt);
            PosVel *= Mathf.Exp(-13f * dt);
            var wasAbove = Pos.z <= goal.z;
            Pos += PosVel * dt;
            // it can bounce sideways and up, but never sink past where it lands: overshooting into the table would
            // put it behind the cards under it on a pile, and their numbers would show through
            if (wasAbove && Pos.z > goal.z) { Pos.z = goal.z; if (PosVel.z > 0f) PosVel.z = 0f; }

            // rotation: the target, plus a lean into the motion, plus a gentle sway at rest
            var lean = new Vector3(
                Mathf.Clamp(PosVel.y * 2.2f, -28f, 28f),      // moving up: the top tips back
                Mathf.Clamp(-PosVel.x * 2.0f, -28f, 28f),     // moving sideways: turns towards where it's going
                Mathf.Clamp(-PosVel.x * 1.6f, -22f, 22f)) * Lean; // and rolls like it's hanging from a string
            // tipping towards or away from you fades out as it comes down onto the table (a corner dipping into a pile
            // would go behind the cards under it); the in-plane roll stays
            var air = Mathf.Clamp01(-Mathf.Min(Pos.z, TPos.z) / 0.8f);
            lean.x *= air; lean.y *= air;
            var sway = Sway ? new Vector3(Mathf.Sin(time * 0.9f + Phase) * 2.2f, Mathf.Cos(time * 0.8f + Phase * 1.3f) * 2.6f, Mathf.Sin(time * 1.25f + Phase) * 1.1f) : Vector3.zero;
            var want = TRot + lean + sway;
            // the turn the short way round
            var diff = new Vector3(Mathf.DeltaAngle(Rot.x, want.x), Mathf.DeltaAngle(Rot.y, want.y), Mathf.DeltaAngle(Rot.z, want.z));
            RotVel += diff * (210f * dt);
            RotVel *= Mathf.Exp(-15f * dt);
            RotVel = Vector3.ClampMagnitude(RotVel, 1100f);
            Rot += RotVel * dt;

            ScaleVel += (TScale - Scale) * (260f * dt);
            ScaleVel *= Mathf.Exp(-16f * dt);
            Scale = Mathf.Clamp(Scale + ScaleVel * dt, 0.05f, 2.5f);

            Glow = Mathf.Lerp(Glow, TGlow, 1f - Mathf.Exp(-dt * 10f));
        }

        public void Apply()
        {
            Root.localPosition = Pos;
            Root.localScale = Vector3.one * Scale;
            Tilt.localRotation = Quaternion.Euler(Rot);
            // the glare follows the tilt (and a little of the motion)
            var tilt = new Vector4(Mathf.DeltaAngle(0f, Rot.y) / 25f + PosVel.x * 0.03f, -Mathf.DeltaAngle(0f, Rot.x) / 25f + PosVel.y * 0.03f, 0f, 0f);
            if (Mathf.Abs(Mathf.DeltaAngle(0f, Rot.y)) > 90f) tilt.x = -Mathf.DeltaAngle(180f, Rot.y) / 25f;
            FaceMat.SetVector("_Tilt", tilt);
            BackMat.SetVector("_Tilt", tilt);
            FaceMat.SetFloat("_Glow", Glow);
            BackMat.SetFloat("_Glow", Glow);
            // the shadow stays flat on the table, further off and softer the higher the card is
            var lift = Mathf.Max(0f, -Pos.z);
            Shadow.localPosition = new Vector3(Pos.x + 0.12f + lift * 0.1f, Pos.y - 0.16f - lift * 0.14f, 0.05f);
            Shadow.localScale = new Vector3(W * Scale * (1.05f + lift * 0.05f), H * Scale * (1.05f + lift * 0.05f), 1f);
            Shadow.localRotation = Quaternion.Euler(0f, 0f, Rot.z);
            ShadowMat.SetFloat("_Alpha", Mathf.Clamp(0.45f - lift * 0.06f, 0.12f, 0.45f));
        }

        /// <summary>Colours the card for its number (cool blue for low numbers up to hot red for high ones).</summary>
        public void Paint(int top)
        {
            var v = top <= 1 ? 0f : (Value - 1f) / (top - 1f);
            var hue = Mathf.Lerp(0.62f, 0.0f, v);
            if (hue < 0f) hue += 1f;
            FaceMat.SetColor("_Color", Color.HSVToRGB(hue, 0.55f, 0.97f));
            FaceMat.SetColor("_Color2", Color.HSVToRGB(hue, 0.78f, 0.72f));
            FaceMat.SetColor("_Panel", Color.HSVToRGB(hue, 0.07f, 1f));
            FaceMat.SetFloat("_Value", v);
            var ink = Color.HSVToRGB(hue, 0.85f, 0.32f);
            Big.color = ink;
            CornerA.color = ink;
            CornerB.color = ink;
            var s = Value.ToString();
            Big.text = s; CornerA.text = s; CornerB.text = s;
        }

        // ------------------------------------------------------------------ building

        private static Mesh _quad;

        private static Mesh Quad
        {
            get
            {
                if (_quad != null) return _quad;
                _quad = new Mesh { name = "Card quad" };
                _quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
                _quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
                _quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                _quad.RecalculateNormals();
                _quad.RecalculateBounds();
                return _quad;
            }
        }

        public static GameObject MakeQuad(string name, Transform parent, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = Quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        public static CardView Make(int value, Transform parent, Shader card, Material text, Font font)
        {
            var c = new CardView { Value = value, Phase = value * 1.7f };
            c.Root = new GameObject("Card " + value).transform;
            c.Root.SetParent(parent, false);
            c.Tilt = new GameObject("Tilt").transform;
            c.Tilt.SetParent(c.Root, false);

            c.FaceMat = new Material(card);
            c.FaceMat.SetVector("_Size", new Vector4(W, H, 0.16f, 0));
            var face = MakeQuad("Face", c.Tilt, c.FaceMat);
            face.transform.localScale = new Vector3(W, H, 1f);

            c.BackMat = new Material(card);
            c.BackMat.SetVector("_Size", new Vector4(W, H, 0.16f, 0));
            c.BackMat.SetFloat("_Back", 1f);
            var back = MakeQuad("Back", c.Tilt, c.BackMat);
            back.transform.localScale = new Vector3(W, H, 1f);
            back.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            back.transform.localPosition = new Vector3(0f, 0f, 0.004f);

            c.Big = Text("Number", c.Tilt, text, font, 0.075f, new Vector3(0.12f, 0.02f, -0.003f), 0f);
            c.CornerA = Text("Corner", c.Tilt, text, font, 0.024f, new Vector3(0.5f, 0.82f, -0.003f), 0f);
            c.CornerB = Text("Corner", c.Tilt, text, font, 0.024f, new Vector3(-0.26f, -0.82f, -0.003f), 180f);

            c.ShadowMat = new Material(card);
            c.ShadowMat.SetVector("_Size", new Vector4(W, H, 0.16f, 0));
            c.ShadowMat.SetFloat("_Shadow", 1f);
            c.ShadowMat.SetFloat("_ZWrite", 0f);
            c.ShadowMat.renderQueue = 2400; // before the cards: the cards cover it
            c.Shadow = MakeQuad("Shadow " + value, parent, c.ShadowMat).transform;
            return c;
        }

        private static TextMesh Text(string name, Transform parent, Material mat, Font font, float size, Vector3 at, float roll)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, 0f, roll);
            var t = go.AddComponent<TextMesh>();
            t.font = font;
            t.fontSize = 128;
            t.characterSize = size;
            t.anchor = TextAnchor.MiddleCenter;
            t.alignment = TextAlignment.Center;
            t.fontStyle = FontStyle.Bold;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return t;
        }
    }
}

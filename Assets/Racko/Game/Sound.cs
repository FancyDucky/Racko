using System;
using System.Collections.Generic;
using UnityEngine;

namespace Racko.Game
{
    internal enum Sfx { Flick, Place, Slide, Shuffle, Click, Win, Turn, Tick, Pickup, Whoosh, Fanfare }

    /// <summary>
    /// Sound effects, all made in code (no sound files): a papery flick for a card leaving a pile, a soft thock for a
    /// card landing in a rack, a little rising tune for winning a round, a tick
    /// when the mouse moves onto a card, a swish when you pick one up, a whoosh as a deal starts, and a fanfare for
    /// winning the whole game. A file named after an effect in
    /// Resources/Racko/Sounds (Flick.wav, Win.wav...) replaces the made-up one.
    /// </summary>
    internal static class Sound
    {
        private static AudioSource _src;
        private static readonly Dictionary<Sfx, AudioClip> _clips = new Dictionary<Sfx, AudioClip>();
        private const int Rate = 44100;
        public static float Volume = 0.6f;
        /// <summary>Screenshot mode is silent unless RACKO_SHOTS_VOLUME is set (0.001 can't be heard but still measures).</summary>
        public static bool Silent = Environment.GetEnvironmentVariable("RACKO_SHOTS") != null && Environment.GetEnvironmentVariable("RACKO_SHOTS_VOLUME") == null;

        static Sound()
        {
            float v;
            if (float.TryParse(Environment.GetEnvironmentVariable("RACKO_SHOTS_VOLUME") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) Volume = v;
        }

        /// <summary>How loud the game's output is right now (for checking sound works without listening).</summary>
        public static float Level()
        {
            var data = new float[1024];
            AudioListener.GetOutputData(data, 0);
            var sum = 0f;
            foreach (var x in data) sum += x * x;
            return Mathf.Sqrt(sum / data.Length);
        }

        public static void Play(Sfx s, float volume = 1f, float pitch = 1f)
        {
            if (Silent) return;
            if (_src == null)
            {
                var go = new GameObject("Sound");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _src = go.AddComponent<AudioSource>();
                _src.playOnAwake = false;
            }
            _src.pitch = pitch * UnityEngine.Random.Range(0.96f, 1.04f);
            _src.PlayOneShot(Clip(s), volume * Volume);
        }

        private static AudioClip Clip(Sfx s)
        {
            AudioClip c;
            if (_clips.TryGetValue(s, out c)) return c;
            c = Resources.Load<AudioClip>("Racko/Sounds/" + s) ?? Make(s);
            _clips[s] = c;
            return c;
        }

        private static AudioClip Make(Sfx s)
        {
            float[] d;
            var rng = new System.Random((int)s + 7);
            Func<float> noise = () => (float)(rng.NextDouble() * 2.0 - 1.0);
            switch (s)
            {
                case Sfx.Flick:
                {
                    // a short burst of brightened noise that falls away fast
                    d = new float[(int)(Rate * 0.09f)];
                    float lp = 0f, prev = 0f;
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        var n = noise();
                        lp += (n - lp) * 0.5f;
                        var hp = lp - prev; prev = lp;
                        d[k] = (hp * 1.6f + lp * 0.4f) * Mathf.Exp(-t * 55f) * Mathf.Min(1f, t * 900f);
                    }
                    break;
                }
                case Sfx.Slide:
                {
                    d = new float[(int)(Rate * 0.16f)];
                    float lp = 0f;
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        lp += (noise() - lp) * 0.18f;
                        d[k] = lp * 1.4f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.16f));
                    }
                    break;
                }
                case Sfx.Place:
                {
                    // a low knock (a dropping sine) with a tap of noise on top
                    d = new float[(int)(Rate * 0.14f)];
                    var ph = 0f;
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        var f = 180f + 260f * Mathf.Exp(-t * 60f);
                        ph += 2f * Mathf.PI * f / Rate;
                        d[k] = Mathf.Sin(ph) * Mathf.Exp(-t * 32f) * 0.8f + noise() * Mathf.Exp(-t * 160f) * 0.35f;
                    }
                    break;
                }
                case Sfx.Shuffle:
                {
                    // a run of little flicks
                    d = new float[(int)(Rate * 0.5f)];
                    for (var j = 0; j < 12; j++)
                    {
                        var start = (int)(Rate * (j * 0.035f + 0.01f * (float)rng.NextDouble()));
                        float lp = 0f;
                        for (var k = 0; k < Rate * 0.05f && start + k < d.Length; k++)
                        {
                            lp += (noise() - lp) * 0.45f;
                            d[start + k] += lp * Mathf.Exp(-k / (float)Rate * 70f) * 0.7f;
                        }
                    }
                    break;
                }
                case Sfx.Click:
                {
                    d = new float[(int)(Rate * 0.05f)];
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        d[k] = Mathf.Sin(2f * Mathf.PI * 1250f * t) * Mathf.Exp(-t * 90f) * 0.45f;
                    }
                    break;
                }
                case Sfx.Turn:
                {
                    d = new float[(int)(Rate * 0.35f)];
                    var notes = new[] { 659.3f, 880f };
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        var n = t < 0.12f ? 0 : 1;
                        var tt = t - n * 0.12f;
                        d[k] = Mathf.Sin(2f * Mathf.PI * notes[n] * t) * Mathf.Exp(-tt * 14f) * 0.3f;
                    }
                    break;
                }
                case Sfx.Tick:
                {
                    // a tiny high blip (hovering a card)
                    d = new float[(int)(Rate * 0.03f)];
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        d[k] = Mathf.Sin(2f * Mathf.PI * 2600f * t) * Mathf.Exp(-t * 180f) * 0.25f;
                    }
                    break;
                }
                case Sfx.Pickup:
                {
                    // a quick upward swish with a little chirp: the card lifting off the pile into your hand
                    d = new float[(int)(Rate * 0.14f)];
                    float lp = 0f, ph = 0f;
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        var a = Mathf.Lerp(0.08f, 0.6f, t / 0.14f); // the filter opens up: brighter as it rises
                        lp += (noise() - lp) * a;
                        ph += 2f * Mathf.PI * (500f + 2200f * t / 0.14f) / Rate;
                        var env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.14f));
                        d[k] = (lp * 0.7f + Mathf.Sin(ph) * 0.12f) * env;
                    }
                    break;
                }
                case Sfx.Whoosh:
                {
                    // air rushing past: noise through a filter that sweeps up and back down, swelling and fading
                    d = new float[(int)(Rate * 0.45f)];
                    float lp = 0f, lp2 = 0f;
                    for (var k = 0; k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        var u = t / 0.45f;
                        var a = 0.03f + 0.25f * Mathf.Sin(Mathf.PI * u);
                        lp += (noise() - lp) * a;
                        lp2 += (lp - lp2) * a;
                        d[k] = (lp - lp2 * 0.6f) * 2.2f * Mathf.Pow(Mathf.Sin(Mathf.PI * u), 1.5f);
                    }
                    break;
                }
                case Sfx.Fanfare:
                {
                    // winning the game: a bright run up, then a held major chord that rings out
                    d = new float[(int)(Rate * 2.2f)];
                    var run = new[] { 392f, 523.3f, 659.3f, 784f };
                    for (var j = 0; j < run.Length; j++)
                    {
                        var start = (int)(Rate * j * 0.11f);
                        for (var k = 0; k < Rate * 0.3f && start + k < d.Length; k++)
                        {
                            var t = k / (float)Rate;
                            d[start + k] += (Mathf.Sin(2f * Mathf.PI * run[j] * t) + 0.35f * Mathf.Sin(4f * Mathf.PI * run[j] * t)) * Mathf.Exp(-t * 9f) * 0.2f;
                        }
                    }
                    var chord = new[] { 523.3f, 659.3f, 784f, 1046.5f };
                    var from = (int)(Rate * 0.46f);
                    for (var k = 0; from + k < d.Length; k++)
                    {
                        var t = k / (float)Rate;
                        var env = Mathf.Min(1f, t * 40f) * Mathf.Exp(-t * 1.6f);
                        var v = 0f;
                        foreach (var f in chord) v += Mathf.Sin(2f * Mathf.PI * f * t * (1f + 0.002f * Mathf.Sin(t * 30f))) + 0.25f * Mathf.Sin(4f * Mathf.PI * f * t);
                        d[from + k] += v * env * 0.09f;
                    }
                    break;
                }
                default: // Win: a quick rising arpeggio with a bell-ish tone
                {
                    d = new float[(int)(Rate * 1.1f)];
                    var notes = new[] { 523.3f, 659.3f, 784f, 1046.5f };
                    for (var j = 0; j < notes.Length; j++)
                    {
                        var start = (int)(Rate * j * 0.09f);
                        for (var k = 0; start + k < d.Length; k++)
                        {
                            var t = k / (float)Rate;
                            var env = Mathf.Exp(-t * (j == 3 ? 3.5f : 7f));
                            d[start + k] += (Mathf.Sin(2f * Mathf.PI * notes[j] * t) + 0.3f * Mathf.Sin(4f * Mathf.PI * notes[j] * t)) * env * 0.22f;
                        }
                    }
                    break;
                }
            }
            var clip = AudioClip.Create(s.ToString(), d.Length, 1, Rate, false);
            clip.SetData(d, 0);
            return clip;
        }
    }
}

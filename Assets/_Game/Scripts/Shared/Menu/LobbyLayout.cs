using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// The numbers the lobby's name tags are placed with. Shared so that the editor preview
    /// (Game.Editor.MenuSetup.RenderPreview) draws them exactly where Game.Client.LobbyController does.
    /// </summary>
    public static class LobbyLayout
    {
        /// <summary>Height of a tag's lower edge above a character's feet, in metres.</summary>
        public const float TagHeight = 1.98f;

        /// <summary>Distance from the camera at which a tag is drawn at full size (the player's own slot).</summary>
        public const float FullSizeDistance = 4.25f;

        /// <summary>Tags shrink a little with distance, so the back row does not shout over the front.</summary>
        public static float TagScale(float distance) =>
            Mathf.Clamp(Mathf.Sqrt(FullSizeDistance / Mathf.Max(0.5f, distance)), 0.62f, 1f);

        /// <summary>A tag before it is placed: where it wants to be (bottom centre), how big it is, how far its character stands.</summary>
        public struct TagBox
        {
            public Vector2 Anchor;
            public Vector2 Size;
            public float Distance;
        }

        /// <summary>Space kept between two tags, in canvas units.</summary>
        public const float TagGap = 6f;

        private static readonly List<int> s_Order = new();
        private static readonly List<Rect> s_Placed = new();

        /// <summary>
        /// Where each tag goes (bottom centre) so that none covers another or a face: a tag stays
        /// over its own head unless a character nearer the camera has a tag in the same column,
        /// in which case it goes on top of that one. From a low camera the people at the back are
        /// half hidden behind those in front, and their tags would otherwise land on the faces
        /// of the front row; this stacks them above the group instead.
        /// </summary>
        public static void ResolveTags(IReadOnlyList<TagBox> tags, IList<Vector2> positions)
        {
            s_Order.Clear();
            for (var i = 0; i < tags.Count; i++) s_Order.Add(i);
            s_Order.Sort((a, b) => tags[a].Distance.CompareTo(tags[b].Distance));
            s_Placed.Clear();

            foreach (var index in s_Order)
            {
                var tag = tags[index];
                var position = tag.Anchor;
                // Each pass can only move the tag up, past one more of the tags already placed.
                for (var pass = 0; pass <= s_Placed.Count; pass++)
                {
                    var moved = false;
                    foreach (var other in s_Placed)
                    {
                        var sameColumn = Mathf.Abs(position.x - other.center.x) < (tag.Size.x + other.width) * 0.5f + TagGap;
                        if (!sameColumn || position.y >= other.yMax + TagGap - 0.01f) continue;
                        position.y = other.yMax + TagGap;
                        moved = true;
                    }
                    if (!moved) break;
                }
                s_Placed.Add(new Rect(position.x - tag.Size.x * 0.5f, position.y, tag.Size.x, tag.Size.y));
                positions[index] = position;
            }
        }
    }
}

using System.Collections.Generic;

namespace Game.Shared
{
    /// <summary>
    /// Who holds which lucky number (GAME_DESIGN.md §4.1): humans choose freely, with no limit
    /// on how many share a face (Sahan, 2026-11-11; the cap of two is gone). Bots, and humans
    /// who have not chosen when the match starts, are dealt the least-used faces, so the
    /// numbers stay spread out. Pure, unit-tested.
    /// </summary>
    public static class LuckyNumberRules
    {
        public const int Unassigned = 0;

        /// <summary>How many of <paramref name="numbers"/> hold each face. Index 0 counts the unassigned.</summary>
        public static int[] Count(IEnumerable<int> numbers)
        {
            var counts = new int[TierRule.Faces + 1];
            foreach (var n in numbers) counts[TierRule.IsFace(n) ? n : Unassigned]++;
            return counts;
        }

        /// <summary>
        /// Fills every <see cref="Unassigned"/> slot in <paramref name="numbers"/> in place:
        /// each takes the face with the fewest holders so far (ties broken at random).
        /// </summary>
        public static void AssignLeftovers(IList<int> numbers, System.Random rng)
        {
            var counts = Count(numbers);
            var ties = new List<int>(TierRule.Faces);
            for (var i = 0; i < numbers.Count; i++)
            {
                if (TierRule.IsFace(numbers[i])) continue;

                var fewest = int.MaxValue;
                for (var face = 1; face <= TierRule.Faces; face++)
                    if (counts[face] < fewest) fewest = counts[face];
                ties.Clear();
                for (var face = 1; face <= TierRule.Faces; face++)
                    if (counts[face] == fewest) ties.Add(face);

                var pick = ties[rng.Next(ties.Count)];
                numbers[i] = pick;
                counts[pick]++;
            }
        }
    }
}

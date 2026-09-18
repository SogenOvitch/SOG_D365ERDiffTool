namespace D365ERDiffTool.Diff;

/// <summary>
/// Myers' O(ND) difference algorithm in its linear-space divide-and-conquer form.
/// <para>
/// The sequences here are whole configuration files: 48 078 lines in the model mapping sample. A
/// Levenshtein DP table over that is 2.3 billion cells, so the classic table is not an option.
/// Myers costs O((N+M)·D) where D is the number of edits — a few hundred between two versions of
/// the same configuration, a couple of thousand between a child and its parent — which keeps a
/// full-file comparison well under a second.
/// </para>
/// <para>
/// Inputs are hashed to <see cref="int"/> by the caller so the inner comparison is an integer
/// compare rather than a string one; that inner loop runs tens of millions of times.
/// </para>
/// </summary>
public static class MyersDiff
{
    /// <summary>
    /// Marks which elements of each side are not part of the longest common subsequence.
    /// <c>modifiedA[i]</c> means A[i] has no counterpart in B, and likewise for B.
    /// </summary>
    public static (bool[] ModifiedA, bool[] ModifiedB) Compare(int[] a, int[] b)
    {
        var modifiedA = new bool[a.Length + 1];
        var modifiedB = new bool[b.Length + 1];

        // One pair of vectors is allocated here and threaded through the recursion: the algorithm
        // is only linear in space if the k-line vectors are not reallocated per call.
        var max = a.Length + b.Length + 1;
        var downVector = new int[2 * max + 2];
        var upVector = new int[2 * max + 2];

        Lcs(a, 0, a.Length, b, 0, b.Length, modifiedA, modifiedB, downVector, upVector);

        return (modifiedA, modifiedB);
    }

    private static void Lcs(
        int[] a, int lowerA, int upperA,
        int[] b, int lowerB, int upperB,
        bool[] modifiedA, bool[] modifiedB,
        int[] downVector, int[] upVector)
    {
        // Trimming the common head and tail before searching is what makes this cheap on real
        // files: two versions of a configuration share tens of thousands of identical lines, and
        // every one trimmed here is one the middle-snake search never has to consider.
        while (lowerA < upperA && lowerB < upperB && a[lowerA] == b[lowerB])
        {
            lowerA++;
            lowerB++;
        }

        while (lowerA < upperA && lowerB < upperB && a[upperA - 1] == b[upperB - 1])
        {
            upperA--;
            upperB--;
        }

        if (lowerA == upperA)
        {
            while (lowerB < upperB) modifiedB[lowerB++] = true;
        }
        else if (lowerB == upperB)
        {
            while (lowerA < upperA) modifiedA[lowerA++] = true;
        }
        else
        {
            var (x, y) = MiddleSnake(a, lowerA, upperA, b, lowerB, upperB, downVector, upVector);
            Lcs(a, lowerA, x, b, lowerB, y, modifiedA, modifiedB, downVector, upVector);
            Lcs(a, x, upperA, b, y, upperB, modifiedA, modifiedB, downVector, upVector);
        }
    }

    /// <summary>
    /// Finds the middle snake of the optimal edit path by running the greedy search forward from
    /// the top-left and backward from the bottom-right until the two frontiers overlap. The
    /// overlap point splits the problem in half without ever materialising the edit graph.
    /// </summary>
    private static (int X, int Y) MiddleSnake(
        int[] a, int lowerA, int upperA,
        int[] b, int lowerB, int upperB,
        int[] downVector, int[] upVector)
    {
        var max = a.Length + b.Length + 1;

        var downK = lowerA - lowerB;   // k-line the forward search starts on
        var upK = upperA - upperB;     // k-line the backward search starts on

        var delta = (upperA - lowerA) - (upperB - lowerB);
        var oddDelta = (delta & 1) != 0;

        // The vectors are indexed by k, which runs negative, so both halves carry an offset that
        // recentres them on the diagonal their own search started from.
        var downOffset = max - downK;
        var upOffset = max - upK;

        var maxD = ((upperA - lowerA + upperB - lowerB) / 2) + 1;

        downVector[downOffset + downK + 1] = lowerA;
        upVector[upOffset + upK - 1] = upperA;

        for (var d = 0; d <= maxD; d++)
        {
            for (var k = downK - d; k <= downK + d; k += 2)
            {
                int x;
                if (k == downK - d)
                {
                    x = downVector[downOffset + k + 1];     // step down
                }
                else
                {
                    x = downVector[downOffset + k - 1] + 1; // step right
                    if (k < downK + d && downVector[downOffset + k + 1] >= x)
                        x = downVector[downOffset + k + 1];
                }

                var y = x - k;

                while (x < upperA && y < upperB && a[x] == b[y])
                {
                    x++;
                    y++;
                }

                downVector[downOffset + k] = x;

                // An odd delta means the two frontiers can only meet during a forward step.
                if (oddDelta && upK - d < k && k < upK + d &&
                    upVector[upOffset + k] <= downVector[downOffset + k])
                {
                    return (downVector[downOffset + k], downVector[downOffset + k] - k);
                }
            }

            for (var k = upK - d; k <= upK + d; k += 2)
            {
                int x;
                if (k == upK + d)
                {
                    x = upVector[upOffset + k - 1];         // step up
                }
                else
                {
                    x = upVector[upOffset + k + 1] - 1;     // step left
                    if (k > upK - d && upVector[upOffset + k - 1] < x)
                        x = upVector[upOffset + k - 1];
                }

                var y = x - k;

                while (x > lowerA && y > lowerB && a[x - 1] == b[y - 1])
                {
                    x--;
                    y--;
                }

                upVector[upOffset + k] = x;

                // An even delta means they can only meet during a backward step.
                if (!oddDelta && downK - d <= k && k <= downK + d &&
                    upVector[upOffset + k] <= downVector[downOffset + k])
                {
                    return (downVector[downOffset + k], downVector[downOffset + k] - k);
                }
            }
        }

        // Unreachable: the frontiers are guaranteed to meet within maxD steps.
        throw new InvalidOperationException("Myers diff found no middle snake.");
    }
}

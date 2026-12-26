using DesktopIsland.Services;

namespace DesktopIsland.Modules.VirtualPet;

/// <summary>
/// Composes hollow 1-bit Tamagotchi frames on a 24x24 LCD grid from a species body, a face, limbs and props.
/// '#' = lit pixel, 'o' = erase (used by props that cover the pet), '.' = leave untouched.
/// </summary>
internal static class PetSpriteArt
{
    public const int Size = 24;
    private const int FloorY = 23;

    private enum Eyes { Open, Closed, Happy, Dizzy }
    private enum Mouth { Normal, Open, Chew, Smile, Sad }
    private enum Feet { Stand, StepA, StepB, KickLeft, KickRight, Air }
    private enum Arms { Down, Out, LeftUp, RightUp }

    private sealed record Species(
        string[] Head, string[] Body, string[] Tail, int TailX, int TailY,
        int EyeLeft, int EyeRight, int EyeY, int MouthX, string[] Mouth,
        int BodyX, bool Floats = false, bool EyesInBumps = false, bool Profile = false)
    {
        /// <summary>Rounded back shown behind the head while asleep.</summary>
        public string[] CurledBack { get; init; } =
        [
            "....#####...",
            "..##.....#..",
            ".#........#.",
            "#..........#",
            "#..........#",
            "#..........#",
            "############",
        ];
    }

    private static readonly string[] StandardBody =
    [
        "#......#",
        "#......#",
        "#......#",
        ".######.",
    ];

    private static readonly Species Cat = new(
        Head:
        [
            ".#..........#.",
            "#.#........#.#",
            "#..########..#",
            "#............#",
            "#............#",
            "#............#",
            "#............#",
            "#............#",
            ".#..........#.",
            "..##########..",
        ],
        Body: StandardBody,
        Tail: ["#..", "#..", ".##"], TailX: 0, TailY: 0,
        EyeLeft: 3, EyeRight: 10, EyeY: 4, MouthX: 4, Mouth: ["#.##.#", ".#..#."], BodyX: 3);

    private static readonly Species Dog = new(
        Head:
        [
            "...########...",
            ".##........##.",
            "###........###",
            "###........###",
            "###........###",
            "###........###",
            "###........###",
            ".##........##.",
            "...########...",
        ],
        Body: StandardBody,
        Tail: ["#..", ".#.", "..#"], TailX: 0, TailY: 0,
        EyeLeft: 4, EyeRight: 9, EyeY: 2, MouthX: 5, Mouth: [".##.", "####", ".##."], BodyX: 3);

    private static readonly Species Dino = new(
        Head:
        [
            "....######....",
            "..##......#...",
            "...#.......##.",
            "..##.........#",
            "...#.........#",
            "..##.........#",
            "...#.........#",
            "..##........#.",
            "...#########..",
        ],
        Body:
        [
            "##......#.",
            ".#......##",
            "##......#.",
            "..######..",
        ],
        Tail: ["#....", "##...", "#.#..", ".####"], TailX: -3, TailY: 0,
        EyeLeft: 7, EyeRight: 7, EyeY: 2, MouthX: 8, Mouth: ["#####"], BodyX: 2, Profile: true)
    {
        CurledBack =
        [
            "....#.#.....",
            "..#.#####...",
            "..##.....#..",
            "##........#.",
            ".#.........#",
            "##.........#",
            "#..........#",
            "############",
        ]
    };

    private static readonly Species Ghost = new(
        Head:
        [
            "....######....",
            "..##......##..",
            ".#..........#.",
            ".#..........#.",
            "#............#",
            "#............#",
            "#............#",
            "#............#",
            "#............#",
        ],
        Body:
        [
            "#............#",
            "#............#",
        ],
        Tail: [], TailX: 0, TailY: 0,
        EyeLeft: 4, EyeRight: 9, EyeY: 4, MouthX: 6, Mouth: ["##"], BodyX: 0, Floats: true);

    private static readonly Species Fox = new(
        Head:
        [
            ".#..........#.",
            "###........###",
            "####......####",
            "#..########..#",
            "#............#",
            "#............#",
            "#............#",
            "#............#",
            "##..........##",
            "..##......##..",
            "....######....",
        ],
        Body: StandardBody[1..],
        Tail: [".##..", "####.", "#.##.", "#...#", ".####"], TailX: -2, TailY: -1,
        EyeLeft: 4, EyeRight: 9, EyeY: 5, MouthX: 5, Mouth: ["####", ".##."], BodyX: 3)
    {
        CurledBack =
        [
            "....#####...",
            "..##.....#..",
            ".#........#.",
            "###........#",
            "#####......#",
            "######.....#",
            "############",
        ]
    };

    private static readonly Species Frog = new(
        Head:
        [
            "..###....###..",
            ".#...#..#...#.",
            ".#...####...#.",
            ".#..........#.",
            "#............#",
            "#............#",
            "#............#",
            ".#..........#.",
            "..##########..",
        ],
        Body:
        [
            ".#........#.",
            "#.#......#.#",
            "#..######..#",
        ],
        Tail: [], TailX: 0, TailY: 0,
        EyeLeft: 3, EyeRight: 10, EyeY: 2, MouthX: 3, Mouth: ["#......#", ".######."], BodyX: 1, EyesInBumps: true);

    private static Species Get(PetSpecies s) => s switch
    {
        PetSpecies.Dog => Dog,
        PetSpecies.Dino => Dino,
        PetSpecies.Ghost => Ghost,
        PetSpecies.Fox => Fox,
        PetSpecies.Frog => Frog,
        _ => Cat
    };

    // ---- Props -------------------------------------------------------------------------------

    private static readonly string[][] Food =
    [
        [".#####.", "#o#o#o#", "#ooooo#", "#######", "#ooooo#", ".#####."],
        ["...###.", ".##o#o#", "..#ooo#", ".######", "#ooooo#", ".#####."],
        [".....#.", "....#o#", "...#oo#", "....###", "...#oo#", "....##."],
        [".......", ".......", ".......", ".......", ".#...#.", "...#..."],
    ];

    private static readonly string[] BigHeart = [".##.##.", "#######", "#######", ".#####.", "..###..", "...#..."];
    private static readonly string[] SmallHeart = ["#.#", "###", ".#."];
    private static readonly string[] Note = [".##", ".#.", ".#.", "##.", "##."];
    private static readonly string[] DoubleNote = [".####", ".#..#", ".#..#", "##.##", "##.##"];
    private static readonly string[] SmallZ = ["###", ".#.", "###"];
    private static readonly string[] BigZ = ["#####", "...#.", "..#..", ".#...", "#####"];
    private static readonly string[] Bubble = [".##.", "#oo#", "#oo#", ".##."];
    private static readonly string[] SmallBubble = [".#.", "#o#", ".#."];
    private static readonly string[] Stink = ["#.", ".#", "#.", ".#"];
    private static readonly string[] Sparkle = [".#.", "#.#", ".#."];

    // ---- Frames ------------------------------------------------------------------------------

    /// <param name="compact">
    /// Sitting poses for the compact pill, where only the bottom 15 rows are visible at an integer pixel scale.
    /// </param>
    public static string[][] GetFrames(PetSpecies species, PetAnimationState state, bool compact = false)
    {
        var s = Get(species);
        return compact ? GetCompactFrames(s, state) : GetStageFrames(s, state);
    }

    private static string[][] GetCompactFrames(Species s, PetAnimationState state) => state switch
    {
        PetAnimationState.Sleep =>
        [
            Curled(s, 0, centered: true).Rows,
            Curled(s, 0, centered: true).Put(SmallZ, 19, 9).Rows,
            Curled(s, 1, centered: true).Put(SmallZ, 20, 9).Rows,
            Curled(s, 1, centered: true).Put(SmallZ, 21, 9).Rows,
            Curled(s, 1, centered: true).Rows,
            Curled(s, 0, centered: true).Rows,
        ],
        PetAnimationState.Walk =>
        [
            Pet(s, Eyes.Open, Mouth.Normal, Feet.StepA, squash: 2, faceDx: 1).Rows,
            Pet(s, Eyes.Open, Mouth.Normal, lift: 1, squash: 2, faceDx: 1).Rows,
            Pet(s, Eyes.Open, Mouth.Normal, Feet.StepB, squash: 2, faceDx: 1).Rows,
            Pet(s, Eyes.Open, Mouth.Normal, lift: 1, squash: 2, faceDx: 1).Rows,
        ],
        PetAnimationState.Dance =>
        [
            Pet(s, Eyes.Happy, Mouth.Smile, Feet.KickRight, squash: 2, headDx: -1).Put(Note, 20, 10).Rows,
            Pet(s, Eyes.Open, Mouth.Smile, squash: 3).Rows,
            Pet(s, Eyes.Happy, Mouth.Smile, Feet.KickLeft, squash: 2, headDx: 1).Put(Note, 0, 10).Rows,
            Pet(s, Eyes.Open, Mouth.Smile, squash: 3).Rows,
        ],
        PetAnimationState.Dirty =>
        [
            Pet(s, Eyes.Dizzy, Mouth.Sad, squash: 2).Put(Stink, 1, 12).Put(Stink, 21, 10).Rows,
            Pet(s, Eyes.Dizzy, Mouth.Sad, squash: 3).Put(Stink, 1, 10).Put(Stink, 21, 12).Rows,
        ],
        PetAnimationState.Eat =>
        [
            Pet(s, Eyes.Open, Mouth.Open, squash: 2).Rows,
            Pet(s, Eyes.Happy, Mouth.Chew, squash: 3).Rows,
        ],
        PetAnimationState.Wash =>
        [
            Pet(s, Eyes.Closed, Mouth.Smile, squash: 2).Put(Bubble, 0, 15).Put(SmallBubble, 20, 12).Rows,
            Pet(s, Eyes.Happy, Mouth.Smile, squash: 3).Put(SmallBubble, 1, 12).Put(Bubble, 20, 16).Rows,
        ],
        PetAnimationState.Play or PetAnimationState.Love =>
        [
            Pet(s, Eyes.Happy, Mouth.Smile, squash: 3).Rows,
            Pet(s, Eyes.Happy, Mouth.Smile, Feet.Air, lift: 1, squash: 2).Rows,
        ],
        _ =>
        [
            Pet(s, Eyes.Open, Mouth.Normal, squash: 2).Rows,
            Pet(s, Eyes.Open, Mouth.Normal, squash: 3).Rows,
            Pet(s, Eyes.Open, Mouth.Normal, squash: 2).Rows,
            Pet(s, Eyes.Closed, Mouth.Normal, squash: 3).Rows,
        ]
    };

    private static string[][] GetStageFrames(Species s, PetAnimationState state)
    {
        switch (state)
        {
            case PetAnimationState.Love:
                return
                [
                    Pet(s, Eyes.Happy, Mouth.Smile, squash: 1).Put(SmallHeart, 19, 5).Rows,
                    Pet(s, Eyes.Happy, Mouth.Smile, Feet.Stand, Arms.Out).Put(BigHeart, 16, 1).Rows,
                    Pet(s, Eyes.Happy, Mouth.Smile, squash: 1).Put(BigHeart, 16, 0).Put(SmallHeart, 0, 5).Rows,
                    Pet(s, Eyes.Happy, Mouth.Smile, Feet.Stand, Arms.Out).Put(SmallHeart, 19, 1).Put(SmallHeart, 0, 2).Rows,
                ];

            case PetAnimationState.Walk:
                return
                [
                    Pet(s, Eyes.Open, Mouth.Normal, Feet.StepA, faceDx: 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Normal, Feet.Stand, lift: 1, faceDx: 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Normal, Feet.StepB, faceDx: 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Normal, Feet.Stand, lift: 1, faceDx: 1).Rows,
                ];

            case PetAnimationState.Eat:
            {
                var frames = new List<string[]>();
                for (var bite = 0; bite < 3; bite++)
                {
                    frames.Add(Pet(s, Eyes.Open, Mouth.Open, dx: -4, faceDx: 1).Put(Food[bite], 17, FloorY - 5).Rows);
                    frames.Add(Pet(s, Eyes.Happy, Mouth.Chew, dx: -4, faceDx: 1, squash: 1).Put(Food[bite + 1], 17, FloorY - 5).Rows);
                }

                frames.Add(Pet(s, Eyes.Closed, Mouth.Chew, dx: -4).Rows);
                frames.Add(Pet(s, Eyes.Happy, Mouth.Smile, Feet.Stand, Arms.Out, dx: -4).Put(Sparkle, 19, 6).Rows);
                return frames.ToArray();
            }

            case PetAnimationState.Wash:
                return
                [
                    Shower(Pet(s, Eyes.Closed, Mouth.Smile), 0).Put(Bubble, 1, 17).Put(SmallBubble, 19, 14).Rows,
                    Shower(Pet(s, Eyes.Closed, Mouth.Smile, squash: 1), 1).Put(Bubble, 18, 18).Put(SmallBubble, 1, 13).Put(SmallBubble, 9, 19).Rows,
                    Shower(Pet(s, Eyes.Happy, Mouth.Smile), 2).Put(Bubble, 0, 15).Put(Bubble, 19, 16).Rows,
                    Shower(Pet(s, Eyes.Closed, Mouth.Smile, squash: 1), 3).Put(SmallBubble, 2, 20).Put(Bubble, 18, 12).Put(SmallBubble, 13, 19).Rows,
                ];

            case PetAnimationState.Play:
                return
                [
                    Pet(s, Eyes.Open, Mouth.Smile, squash: 2).Rows,
                    Pet(s, Eyes.Happy, Mouth.Open, Feet.Air, Arms.Out, lift: 4).Rows,
                    Pet(s, Eyes.Happy, Mouth.Open, Feet.Air, Arms.Out, lift: 6).Put(Sparkle, 0, 12).Put(Sparkle, 21, 12).Rows,
                    Pet(s, Eyes.Happy, Mouth.Open, Feet.Air, Arms.Out, lift: 3).Rows,
                ];

            case PetAnimationState.Dance:
                return
                [
                    Pet(s, Eyes.Happy, Mouth.Smile, Feet.KickRight, Arms.LeftUp, headDx: -2).Put(Note, 20, 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Smile, squash: 2).Put(Note, 20, 3).Rows,
                    Pet(s, Eyes.Happy, Mouth.Smile, Feet.KickLeft, Arms.RightUp, headDx: 2).Put(DoubleNote, 0, 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Smile, squash: 2).Put(DoubleNote, 0, 3).Rows,
                    Pet(s, Eyes.Happy, Mouth.Open, Feet.Air, Arms.Out, lift: 3).Put(Note, 0, 1).Put(Note, 20, 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Smile, squash: 1).Rows,
                ];

            case PetAnimationState.Sleep:
                return
                [
                    Curled(s, 0).Rows,
                    Curled(s, 0).Put(SmallZ, 15, 8).Rows,
                    Curled(s, 1).Put(SmallZ, 16, 6).Rows,
                    Curled(s, 1).Put(BigZ, 17, 2).Rows,
                    Curled(s, 1).Put(BigZ, 18, 0).Rows,
                    Curled(s, 0).Rows,
                ];

            case PetAnimationState.Dirty:
                return
                [
                    Pet(s, Eyes.Dizzy, Mouth.Sad, squash: 1).Put(Stink, 1, 3).Put(Stink, 21, 5).Rows,
                    Pet(s, Eyes.Dizzy, Mouth.Sad, squash: 1, dx: 1).Put(Stink, 1, 1).Put(Stink, 21, 3).Rows,
                    Pet(s, Eyes.Closed, Mouth.Sad, squash: 2).Put(Stink, 0, 4).Put(Stink, 22, 2).Rows,
                ];

            default:
                return
                [
                    Pet(s, Eyes.Open, Mouth.Normal).Rows,
                    Pet(s, Eyes.Open, Mouth.Normal, squash: 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Normal).Rows,
                    Pet(s, Eyes.Closed, Mouth.Normal, squash: 1).Rows,
                    Pet(s, Eyes.Open, Mouth.Normal).Rows,
                    Pet(s, Eyes.Happy, Mouth.Smile, squash: 1).Rows,
                ];
        }
    }

    // ---- Composition -------------------------------------------------------------------------

    private static Grid Pet(
        Species s, Eyes eyes, Mouth mouth, Feet feet = Feet.Stand, Arms arms = Arms.Down,
        int dx = 0, int lift = 0, int squash = 0, int headDx = 0, int faceDx = 0)
    {
        var g = new Grid();
        var x = 5 + dx;
        var feetY = FloorY - lift - (s.Floats ? 1 : 0);
        var bodyTop = feetY - s.Body.Length;
        var headTop = bodyTop - s.Head.Length + squash;

        g.Put(s.Tail, x + s.TailX, bodyTop + s.TailY);
        g.Put(s.Body, x + s.BodyX, bodyTop);
        DrawFeet(g, s, feet, x, feetY);
        DrawArms(g, s, arms, x, bodyTop + (s.Floats ? -2 : 0));

        // The head covers whatever body rows it is squashed onto.
        g.PutSolid(s.Head, x + headDx, headTop);
        DrawFace(g, s, eyes, mouth, x + headDx, headTop, faceDx);
        return g;
    }

    /// <summary>Asleep on the floor: head resting on the ground, the curled-up back rising with each breath.</summary>
    /// <param name="centered">Centers the drawing in the frame instead of leaving room for the large Z.</param>
    private static Grid Curled(Species s, int breath, bool centered = false)
    {
        var g = new Grid();
        var backX = centered ? 2 : 0;
        var headX = centered && s.Floats ? 5 : backX + 6;
        var headTop = FloorY - s.Head.Length + 1;

        if (s.Floats)
        {
            // The ghost has no back to curl; its sheet settles on the floor and puffs up instead.
            headTop = FloorY - s.Head.Length - breath;
            g.Put(breath == 0 ? ["################"] : ["##............##", "################"], headX - 1, FloorY - breath);
        }
        else
        {
            g.PutSolid(s.CurledBack, backX, FloorY - s.CurledBack.Length + 1 - breath);
            if (breath > 0)
            {
                g.Put([s.CurledBack[^1]], backX, FloorY);
                g.Put(["#ooooooo"], backX, FloorY - 1);
            }
        }

        g.PutSolid(s.Head, headX, headTop);
        DrawFace(g, s, Eyes.Closed, s.Profile ? Mouth.Normal : Mouth.Chew, headX, headTop, 0);
        return g;
    }

    private static void DrawFeet(Grid g, Species s, Feet feet, int x, int y)
    {
        if (s.Floats)
        {
            var swapped = feet is Feet.StepA or Feet.KickLeft or Feet.Air;
            g.Put(swapped
                ? ["#.##..##..##.#", ".#..##..##..#."]
                : ["##..##..##..##", "..##..##..##.."], x, y);
            return;
        }

        var left = x + 3;
        var right = x + 8;
        var spread = s.EyesInBumps ? 2 : 0;
        switch (feet)
        {
            case Feet.StepA:
                g.Put(["###"], left - 1, y);
                g.Put(["##"], right, y - 1);
                break;
            case Feet.StepB:
                g.Put(["##"], left + 1, y - 1);
                g.Put(["###"], right, y);
                break;
            case Feet.KickLeft:
                g.Put(["##"], left - 2, y - 1);
                g.Put(["###"], right - 1, y);
                break;
            case Feet.KickRight:
                g.Put(["###"], left, y);
                g.Put(["##"], right + 2, y - 1);
                break;
            case Feet.Air:
                g.Put(["#"], left + 1, y);
                g.Put(["#"], right, y);
                break;
            default:
                g.Put(["###"], left - spread, y);
                g.Put(["###"], right - 1 + spread, y);
                break;
        }
    }

    private static void DrawArms(Grid g, Species s, Arms arms, int x, int y)
    {
        if (arms == Arms.Down)
        {
            return;
        }

        var l = s.Floats ? x - 2 : x + 1;
        var r = s.Floats ? x + 14 : x + 11;
        if (arms is Arms.Out or Arms.LeftUp) g.Put(["#..", ".##"], l - 1, y);
        else g.Put([".#", "#."], l, y + 1);
        if (arms is Arms.Out or Arms.RightUp) g.Put(["..#", "##."], r, y);
        else g.Put(["#.", ".#"], r, y + 1);
    }

    private static void DrawFace(Grid g, Species s, Eyes eyes, Mouth mouth, int x, int y, int faceDx)
    {
        foreach (var ex in new[] { s.EyeLeft, s.EyeRight }.Distinct())
        {
            var isLeft = ex == s.EyeLeft;
            var px = x + ex + (s.EyesInBumps ? 0 : faceDx);
            var py = y + s.EyeY;
            switch (eyes)
            {
                case Eyes.Open: g.Put(["#", "#"], px, py); break;
                case Eyes.Closed: g.Put(["###"], px - 1, py + 1); break;
                case Eyes.Happy: g.Put([".#.", "#.#"], px - 1, py); break;
                case Eyes.Dizzy: g.Put(isLeft ? ["#.", ".#", "#."] : [".#", "#.", ".#"], isLeft ? px : px - 1, py); break;
            }
        }

        if (s.Profile)
        {
            // Snout seen from the side: the mouth is a slit that reaches the right edge.
            switch (mouth)
            {
                case Mouth.Open: g.Put(["..####", ".#oooo", "..####"], x + 8, y + 5); break;
                case Mouth.Smile: g.Put(["#.....", ".#####"], x + 7, y + 5); break;
                case Mouth.Sad: g.Put([".#####", "#....."], x + 7, y + 6); break;
                default: g.Put(s.Mouth, x + s.MouthX, y + 6); break;
            }

            return;
        }

        // One blank row between the eyes and the mouth keeps both readable.
        var mx = x + 5 + faceDx;
        var my = y + s.EyeY + 3;
        switch (mouth)
        {
            case Mouth.Normal: g.Put(s.Mouth, x + s.MouthX + faceDx, my); break;
            case Mouth.Open: g.Put([".##.", "#..#", ".##."], mx, my - 1 + (s.EyesInBumps ? 1 : 0)); break;
            case Mouth.Chew: g.Put([".##."], mx, my); break;
            case Mouth.Smile when s.EyesInBumps: g.Put(["#......#", ".######."], mx - 2, my); break;
            case Mouth.Smile: g.Put(["#..#", ".##."], mx, my); break;
            case Mouth.Sad: g.Put([".##.", "#..#"], mx, my); break;
        }
    }

    private static Grid Shower(Grid g, int phase)
    {
        g.Put([".#######.", "#########"], 7, 0);
        for (var i = 0; i < 5; i++)
        {
            g.Put(["#"], 5 + (i * 3) + (i > 2 ? 1 : 0), 3 + ((phase + (i * 2)) % 4));
        }

        return g;
    }

    private sealed class Grid
    {
        private readonly char[][] _cells = Enumerable.Range(0, Size).Select(_ => Enumerable.Repeat('.', Size).ToArray()).ToArray();

        public string[] Rows => _cells.Select(r => new string(r)).ToArray();

        public Grid Put(string[] sprite, int x, int y)
        {
            for (var r = 0; r < sprite.Length; r++)
            {
                for (var c = 0; c < sprite[r].Length; c++)
                {
                    var ch = sprite[r][c];
                    if (ch != '.' && x + c is >= 0 and < Size && y + r is >= 0 and < Size)
                    {
                        _cells[y + r][x + c] = ch == 'o' ? '.' : ch;
                    }
                }
            }

            return this;
        }

        /// <summary>Like Put, but the area between the outermost pixels of each row is erased first.</summary>
        public Grid PutSolid(string[] sprite, int x, int y)
        {
            var solid = sprite.Select(row =>
            {
                var first = row.IndexOf('#');
                var last = row.LastIndexOf('#');
                return first < 0 ? row : row[..first] + row[first..(last + 1)].Replace('.', 'o') + row[(last + 1)..];
            }).ToArray();
            return Put(solid, x, y);
        }
    }
}

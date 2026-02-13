using BowlingApp.API.Data;
using BowlingApp.API.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BowlingApp.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class GameController : ControllerBase
    {
        private readonly BowlingContext _context;

        public GameController(BowlingContext context)
        {
            _context = context;
        }

        // POST: api/Game
        // Create a new game with players
        [HttpPost]
        public async Task<ActionResult<Game>> CreateGame([FromBody] List<string> playerNames)
        {
            if (playerNames == null || playerNames.Count == 0)
            {
                return BadRequest("At least one player is required.");
            }

            // Create a new Game
            var game = new Game
            {
                DatePlayed = DateTime.Now,
                IsFinished = false
            };

            // Create Players for each name
            foreach (var name in playerNames)
            {
                var player = new Player
                {
                    Name = name,
                    Frames = new List<Frame>()
                };

                // Initialize 10 empty frames for each player
                for (int i = 1; i <= 10; i++)
                {
                    player.Frames.Add(new Frame
                    {
                        FrameNumber = i,
                        Roll1 = null,
                        Roll2 = null,
                        Roll3 = null,
                        Score = null
                    });
                }

                game.Players.Add(player);
            }

            _context.Games.Add(game);
            await _context.SaveChangesAsync();

            // Return the created game with players
            return CreatedAtAction(nameof(GetGame), new { id = game.Id }, game);
        }

        // GET: api/Game/5
        // Get game details and current scores
        [HttpGet("{id}")]
        public async Task<ActionResult<Game>> GetGame(int id)
        {
            var game = await _context.Games
                .Include(g => g.Players)
                    .ThenInclude(p => p.Frames.OrderBy(f => f.FrameNumber))
                .FirstOrDefaultAsync(g => g.Id == id);

            if (game == null)
            {
                return NotFound();
            }

            return game;
        }

        // POST: api/Game/5/roll
        // Record a roll for a specific player
        [HttpPost("{gameId}/roll")]
        public async Task<IActionResult> Roll(int gameId, [FromBody] RollRequest request)
        {
            // Find the game with players and frames
            var game = await _context.Games
                .Include(g => g.Players)
                    .ThenInclude(p => p.Frames.OrderBy(f => f.FrameNumber))
                .FirstOrDefaultAsync(g => g.Id == gameId);

            if (game == null)
            {
                return NotFound("Game not found.");
            }

            // Find the player
            var player = game.Players.FirstOrDefault(p => p.Id == request.PlayerId);
            if (player == null)
            {
                return NotFound("Player not found.");
            }

            var frames = player.Frames.OrderBy(f => f.FrameNumber).ToList();

            // Find the current frame (first incomplete frame)
            var currentFrame = GetCurrentFrame(frames);
            if (currentFrame == null)
            {
                return BadRequest("Player has completed all frames.");
            }

            // Record the roll
            RecordRoll(currentFrame, request.Pins);

            // Calculate scores for all frames
            CalculateScores(frames);

            // Check if game is finished
            game.IsFinished = CheckGameFinished(game);

            await _context.SaveChangesAsync();

            return Ok();
        }

        private Frame? GetCurrentFrame(List<Frame> frames)
        {
            foreach (var frame in frames)
            {
                if (!IsFrameComplete(frame))
                {
                    return frame;
                }
            }
            return null;
        }

        private bool IsFrameComplete(Frame frame)
        {
            if (frame.FrameNumber < 10)
            {
                // Regular frame: complete if strike or both rolls done
                if (frame.Roll1 == 10) return true; // Strike
                if (frame.Roll1.HasValue && frame.Roll2.HasValue) return true;
                return false;
            }
            else
            {
                // 10th frame special rules
                if (!frame.Roll1.HasValue) return false;
                if (!frame.Roll2.HasValue) return false;

                // If strike or spare, need roll3
                if (frame.Roll1 == 10 || (frame.Roll1 + frame.Roll2 == 10))
                {
                    return frame.Roll3.HasValue;
                }

                return true; // Open frame in 10th, only 2 rolls needed
            }
        }

        private void RecordRoll(Frame frame, int pins)
        {
            if (frame.FrameNumber < 10)
            {
                // Regular frames 1-9
                if (!frame.Roll1.HasValue)
                {
                    frame.Roll1 = pins;
                }
                else if (!frame.Roll2.HasValue)
                {
                    frame.Roll2 = pins;
                }
            }
            else
            {
                // 10th frame
                if (!frame.Roll1.HasValue)
                {
                    frame.Roll1 = pins;
                }
                else if (!frame.Roll2.HasValue)
                {
                    frame.Roll2 = pins;
                }
                else if (!frame.Roll3.HasValue)
                {
                    frame.Roll3 = pins;
                }
            }
        }

        private void CalculateScores(List<Frame> frames)
        {
            int cumulativeScore = 0;

            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                int? frameScore = CalculateFrameScore(frames, i);

                if (frameScore.HasValue)
                {
                    cumulativeScore += frameScore.Value;
                    frame.Score = cumulativeScore;
                }
                else
                {
                    frame.Score = null; // Can't calculate yet (waiting for bonus rolls)
                }
            }
        }

        private int? CalculateFrameScore(List<Frame> frames, int frameIndex)
        {
            var frame = frames[frameIndex];

            if (!frame.Roll1.HasValue)
            {
                return null; // No rolls yet
            }

            if (frameIndex < 9)
            {
                // Frames 1-9
                if (frame.Roll1 == 10)
                {
                    // Strike: 10 + next 2 rolls
                    var nextTwoRolls = GetNextTwoRolls(frames, frameIndex);
                    if (nextTwoRolls == null) return null;
                    return 10 + nextTwoRolls.Value;
                }
                else if (frame.Roll1.HasValue && frame.Roll2.HasValue)
                {
                    if (frame.Roll1 + frame.Roll2 == 10)
                    {
                        // Spare: 10 + next 1 roll
                        var nextRoll = GetNextRoll(frames, frameIndex);
                        if (nextRoll == null) return null;
                        return 10 + nextRoll.Value;
                    }
                    else
                    {
                        // Open frame
                        return frame.Roll1.Value + frame.Roll2.Value;
                    }
                }
                else
                {
                    return null; // Frame not complete
                }
            }
            else
            {
                // 10th frame - just sum all rolls
                int score = frame.Roll1 ?? 0;
                score += frame.Roll2 ?? 0;
                score += frame.Roll3 ?? 0;

                // Only return score if frame is complete
                if (IsFrameComplete(frame))
                {
                    return score;
                }
                return null;
            }
        }

        private int? GetNextRoll(List<Frame> frames, int frameIndex)
        {
            // Get the next roll after the current frame
            if (frameIndex + 1 < frames.Count)
            {
                var nextFrame = frames[frameIndex + 1];
                if (nextFrame.Roll1.HasValue)
                {
                    return nextFrame.Roll1.Value;
                }
            }
            return null;
        }

        private int? GetNextTwoRolls(List<Frame> frames, int frameIndex)
        {
            // Get the next two rolls after the current frame
            List<int> rolls = new List<int>();

            for (int i = frameIndex + 1; i < frames.Count && rolls.Count < 2; i++)
            {
                var nextFrame = frames[i];

                if (nextFrame.Roll1.HasValue)
                {
                    rolls.Add(nextFrame.Roll1.Value);
                }

                if (rolls.Count < 2 && nextFrame.Roll2.HasValue)
                {
                    rolls.Add(nextFrame.Roll2.Value);
                }
            }

            if (rolls.Count == 2)
            {
                return rolls[0] + rolls[1];
            }

            return null;
        }

        private bool CheckGameFinished(Game game)
        {
            foreach (var player in game.Players)
            {
                var frames = player.Frames.OrderBy(f => f.FrameNumber).ToList();
                var frame10 = frames.FirstOrDefault(f => f.FrameNumber == 10);

                if (frame10 == null || !IsFrameComplete(frame10))
                {
                    return false;
                }
            }
            return true;
        }
    }

    public class RollRequest
    {
        public int PlayerId { get; set; }
        public int Pins { get; set; }
    }
}

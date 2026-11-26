using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TowerDefense.Save
{
    // The player's own playthrough (user, 2026-11-26): how many tries each level and challenge took,
    // and a point to go back to before each of them, with everything bought before it kept.
    [Serializable]
    public sealed class PlaytestLog
    {
        public const int MaxArchived = 8;

        public int playthroughNumber = 1;
        public long startedUtcTicks;
        public List<PlaytestStage> stages = new();
        public List<PlaytestCheckpoint> checkpoints = new();
        public List<PlaytestArchive> archived = new();
        // The state just before the last reset, so a wrong click can be taken back.
        public PlaytestCheckpoint undo;
        public bool hasUndo;

        public PlaytestStage FindStage(string key)
        {
            return stages.Find(stage => stage.key == key);
        }

        public PlaytestCheckpoint FindCheckpoint(string key)
        {
            return checkpoints.Find(checkpoint => checkpoint.key == key);
        }

        public int TotalAttempts
        {
            get
            {
                var total = 0;
                foreach (var stage in stages)
                {
                    total += stage.attempts;
                }

                return total;
            }
        }

        public float TotalSeconds
        {
            get
            {
                var total = 0f;
                foreach (var stage in stages)
                {
                    total += stage.playSeconds;
                }

                return total;
            }
        }

        // A run starts. The first run of a stage keeps the state before it as that stage's checkpoint.
        public PlaytestStage RecordStart(string key, string label, bool isChallenge, Func<PlaytestCheckpoint> captureState)
        {
            if (startedUtcTicks == 0)
            {
                startedUtcTicks = DateTime.UtcNow.Ticks;
            }

            var stage = FindStage(key);
            if (stage == null)
            {
                if (FindCheckpoint(key) == null && captureState != null)
                {
                    var checkpoint = captureState();
                    checkpoint.key = key;
                    checkpoint.label = label;
                    checkpoint.isChallenge = isChallenge;
                    checkpoint.createdUtcTicks = DateTime.UtcNow.Ticks;
                    checkpoint.stagesBefore = CloneStages(stages);
                    checkpoints.Add(checkpoint);
                }

                stage = new PlaytestStage { key = key, label = label, isChallenge = isChallenge };
                stages.Add(stage);
            }

            stage.attempts++;
            return stage;
        }

        public void RecordFinish(string key, bool won, int kills, int enemies, float seconds)
        {
            var stage = FindStage(key);
            if (stage == null)
            {
                return;
            }

            stage.playSeconds += Mathf.Max(0f, seconds);
            stage.lastKills = kills;
            stage.enemies = Mathf.Max(stage.enemies, enemies);
            stage.bestKills = Mathf.Max(stage.bestKills, kills);
            if (won)
            {
                stage.wins++;
                if (stage.firstWinAttempt <= 0)
                {
                    stage.firstWinAttempt = stage.attempts;
                }
            }
        }

        // Going back to a checkpoint: this playthrough so far is archived, its stats are cut back
        // to what they were then, and the checkpoints after it are dropped (they are played again).
        public void RewindTo(PlaytestCheckpoint checkpoint, PlaytestCheckpoint currentState, string reason)
        {
            Archive(reason);
            KeepUndo(currentState);
            var index = checkpoints.IndexOf(checkpoint);
            if (index >= 0)
            {
                checkpoints.RemoveRange(index + 1, checkpoints.Count - index - 1);
            }

            stages = CloneStages(checkpoint.stagesBefore);
        }

        public void StartFresh(PlaytestCheckpoint currentState)
        {
            Archive("new playthrough");
            KeepUndo(currentState);
            stages = new List<PlaytestStage>();
            checkpoints = new List<PlaytestCheckpoint>();
            startedUtcTicks = DateTime.UtcNow.Ticks;
            playthroughNumber++;
        }

        // What an earlier try of a stage said, for "last time" beside this one; a copy with the same
        // numbers (a stage kept through a reset) is skipped.
        public PlaytestStage FindPreviousStage(string key, PlaytestStage current = null)
        {
            for (var i = archived.Count - 1; i >= 0; i--)
            {
                var stage = archived[i].stages.Find(entry => entry.key == key);
                var same = current != null && stage != null && stage.attempts == current.attempts && stage.firstWinAttempt == current.firstWinAttempt;
                if (stage != null && stage.attempts > 0 && !same)
                {
                    return stage;
                }
            }

            return null;
        }

        private void Archive(string reason)
        {
            if (stages.Count == 0)
            {
                return;
            }

            archived.Add(new PlaytestArchive
            {
                playthroughNumber = playthroughNumber,
                endedUtcTicks = DateTime.UtcNow.Ticks,
                reason = reason,
                stages = CloneStages(stages)
            });
            while (archived.Count > MaxArchived)
            {
                archived.RemoveAt(0);
            }
        }

        private void KeepUndo(PlaytestCheckpoint currentState)
        {
            if (currentState == null)
            {
                return;
            }

            currentState.key = "undo";
            currentState.label = "Before the last reset";
            currentState.createdUtcTicks = DateTime.UtcNow.Ticks;
            currentState.stagesBefore = CloneStages(stages);
            currentState.checkpointsJson = JsonUtility.ToJson(new CheckpointList { items = checkpoints });
            currentState.playthroughNumber = playthroughNumber;
            currentState.startedUtcTicks = startedUtcTicks;
            undo = currentState;
            hasUndo = true;
        }

        // Undo puts back the stats and checkpoints the reset dropped; the archived copy goes away.
        public PlaytestCheckpoint TakeUndo()
        {
            if (!hasUndo || undo == null)
            {
                return null;
            }

            var state = undo;
            stages = CloneStages(state.stagesBefore);
            checkpoints = string.IsNullOrEmpty(state.checkpointsJson)
                ? new List<PlaytestCheckpoint>()
                : JsonUtility.FromJson<CheckpointList>(state.checkpointsJson)?.items ?? new List<PlaytestCheckpoint>();
            playthroughNumber = state.playthroughNumber;
            startedUtcTicks = state.startedUtcTicks;
            if (archived.Count > 0 && archived[archived.Count - 1].playthroughNumber == playthroughNumber)
            {
                archived.RemoveAt(archived.Count - 1);
            }

            undo = null;
            hasUndo = false;
            return state;
        }

        private static List<PlaytestStage> CloneStages(List<PlaytestStage> source)
        {
            var copy = new List<PlaytestStage>();
            foreach (var stage in source ?? new List<PlaytestStage>())
            {
                copy.Add(stage.Clone());
            }

            return copy;
        }

        [Serializable]
        private sealed class CheckpointList
        {
            public List<PlaytestCheckpoint> items = new();
        }
    }

    [Serializable]
    public sealed class PlaytestStage
    {
        public string key;
        public string label;
        public bool isChallenge;
        public int attempts;
        public int wins;
        public int firstWinAttempt;
        public int bestKills;
        public int lastKills;
        public int enemies;
        public float playSeconds;

        public PlaytestStage Clone()
        {
            return (PlaytestStage)MemberwiseClone();
        }
    }

    [Serializable]
    public sealed class PlaytestCheckpoint
    {
        public string key;
        public string label;
        public bool isChallenge;
        public long createdUtcTicks;
        // The whole player profile then, and every challenge's own setup file.
        public string profileJson;
        public List<PlaytestFile> challengeFiles = new();
        public List<PlaytestStage> stagesBefore = new();
        // Only on the undo state: the checkpoints and number the reset replaced.
        public string checkpointsJson;
        public int playthroughNumber;
        public long startedUtcTicks;
        // A short line for the panel: what was owned then.
        public string summary;
    }

    [Serializable]
    public sealed class PlaytestFile
    {
        public string name;
        public string json;
    }

    [Serializable]
    public sealed class PlaytestArchive
    {
        public int playthroughNumber;
        public long endedUtcTicks;
        public string reason;
        public List<PlaytestStage> stages = new();
    }

    // The log's file, beside the profile. It is not written while tests run, so they never touch it.
    public sealed class PlaytestLogStore
    {
        public const string FileName = "playtest_log.json";
        public const string ChallengeFilePattern = "challenge_budget_*.json";
        private readonly string directory;

        public PlaytestLogStore(string directory = null)
        {
            this.directory = directory ?? Application.persistentDataPath;
        }

        // The playtest panel's own test turns it on for itself.
        public static bool ForceEnabled;

        public static bool DisabledForTests
        {
            get
            {
                var args = Environment.GetCommandLineArgs();
                return !ForceEnabled && Array.IndexOf(args, "-runTests") >= 0;
            }
        }

        public string Directory => directory;

        public PlaytestLog Load()
        {
            var path = Path.Combine(directory, FileName);
            if (!File.Exists(path))
            {
                return new PlaytestLog();
            }

            try
            {
                return JsonUtility.FromJson<PlaytestLog>(File.ReadAllText(path)) ?? new PlaytestLog();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Playtest log could not be read, starting a new one: {exception.Message}");
                return new PlaytestLog();
            }
        }

        public void Save(PlaytestLog log)
        {
            File.WriteAllText(Path.Combine(directory, FileName), JsonUtility.ToJson(log, true));
        }

        public List<PlaytestFile> ReadChallengeFiles()
        {
            var files = new List<PlaytestFile>();
            foreach (var path in System.IO.Directory.GetFiles(directory, ChallengeFilePattern))
            {
                files.Add(new PlaytestFile { name = Path.GetFileName(path), json = File.ReadAllText(path) });
            }

            return files;
        }

        // The challenge setups go back to what they were: files made since are removed.
        public void WriteChallengeFiles(List<PlaytestFile> files)
        {
            foreach (var path in System.IO.Directory.GetFiles(directory, ChallengeFilePattern))
            {
                File.Delete(path);
            }

            foreach (var file in files ?? new List<PlaytestFile>())
            {
                if (!string.IsNullOrEmpty(file?.name) && file.name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                {
                    File.WriteAllText(Path.Combine(directory, file.name), file.json ?? string.Empty);
                }
            }
        }
    }
}

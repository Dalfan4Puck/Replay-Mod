using System;
using System.Collections.Generic;

namespace PuckReplayMod
{
    internal sealed class ReplayPlaybackLoadResult
    {
        public ReplaySessionData Session;
        public SortedList<int, List<ValueTuple<string, object>>> EventMap;
        public ReplayChunkedFileIndex ChunkedIndex;
        /// <summary>
        /// Converter that produced EventMap. Must be reused for ConvertAdditional
        /// so spawn tracking stays consistent and lazy chunks do not re-spawn actors.
        /// </summary>
        public NativeReplayEventConverter Converter;
    }
}

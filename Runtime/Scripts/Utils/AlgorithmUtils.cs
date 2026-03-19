using System;
using System.Collections.Generic;

namespace VRRecorder.Utils {
    public static class AlgorithmUtils {
        /// <summary>
        /// Returns the first index where list[index] >= value.
        /// </summary>
        public static int LowerBound<T>(IList<T> list, T value) where T : IComparable<T> {
            var lo = 0;
            var hi = list.Count;
            
            while(lo < hi) {
                var mid = lo + (hi - lo) / 2;
                if(list[mid].CompareTo(value) < 0) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        /// <summary>
        /// Returns the first index where keySelector(list[index]) >= value.
        /// </summary>
        public static int LowerBound<T, TKey>(IList<T> list, TKey value, Func<T, TKey> keySelector) where TKey : IComparable<TKey> {
            var lo = 0;
            var hi = list.Count;
            
            while(lo < hi) {
                var mid = lo + (hi - lo) / 2;
                if(keySelector(list[mid]).CompareTo(value) < 0)
                    lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        /// <summary>
        /// Returns the first index where list[index] > value.
        /// </summary>
        public static int UpperBound<T>(IList<T> list, T value) where T : IComparable<T> {
            var lo = 0;
            var hi = list.Count;
            
            while(lo < hi) {
                var mid = lo + (hi - lo) / 2;
                if(list[mid].CompareTo(value) <= 0)
                    lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        /// <summary>
        /// Returns the first index where keySelector(list[index]) > value.
        /// </summary>
        public static int UpperBound<T, TKey>(IList<T> list, TKey value, Func<T, TKey> keySelector) where TKey : IComparable<TKey> {
            var lo = 0;
            var hi = list.Count;
            
            while(lo < hi) {
                var mid = lo + (hi - lo) / 2;
                if(keySelector(list[mid]).CompareTo(value) <= 0) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }
    }
}

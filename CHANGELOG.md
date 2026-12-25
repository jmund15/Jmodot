# Changelog

What a game must change when it updates the library. One line for each public type that was renamed, merged or removed: the old name, the new name, and what to change in code or in a saved file. Newest at the bottom.


- `Map<T1, T2>.Remove(T2)` is now `RemoveBySecond`: a call that removes by the second value uses the new name. `Remove(T1)` is unchanged.

## ADDED Requirements

### Requirement: 快照的每个分区都原子发布

`RotationManager.Snapshot` SHALL 可被任意线程在无同步的前提下并发读取，且 SHALL NOT 抛出异常——读到哪一代是允许的（完整旧一代、空、或完整新一代），**读到一半被撕裂不允许**。

快照里的**每一个分区** SHALL 以同样的方式原子发布，SHALL NOT 只有会话字典是原子替换、其余分区是就地改的可变容器。判据是：该分区的更新 SHALL 是"构造一份新的、整体换上去"，SHALL NOT 是"在读者可能正在读的那一份上就地增删"。

只增的诊断记录一类的表 SHALL 同样如此。它们有容量上限、会被裁剪，但这不构成就地改的理由：`List<T>.ToArray()` 会在 `new T[_size]` 与 `Array.Copy(_items, array, _size)` 之间把 `_size` 读第二次，两个读之间只要发生一次写入，拷贝长度就会超过刚分配的数组并抛 `ArgumentException`。

#### Scenario: 并发读取快照的每个分区都不撕裂

- **WHEN** 一个线程在重载期间持续读取快照的每个分区（会话与 rotation 列表、当前 rotation、诊断记录）
- **THEN** 每一次读取都返回完整的一代且不抛异常

#### Scenario: 诊断记录在重载期间被追加

- **WHEN** 重载在读者持续读取快照的同时追加诊断记录
- **THEN** 读者看到的记录要么是追加前的那一份、要么是追加后的那一份，不会看到长度与实际内容不符的一份，也不会抛异常

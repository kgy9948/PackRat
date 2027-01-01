# .stash — PackRat 조각의 모양 · the format of PackRat pieces

파일 하나를 조각 K + M 개로 나눕니다. 아무 조각이나 K 개만 있으면 원본이 똑같이 되살아납니다. PackRat 이 없어도 [stash.py](stash.py) (Python 3) 로 되살릴 수 있습니다: `python3 stash.py 조각이있는폴더 -o 둘곳`. **조각은 암호가 아닙니다.** 앞의 K 조각에는 원본이 그대로 들어 있습니다.

A file is turned into K + M pieces. Any K of them restore it exactly. [stash.py](stash.py) does it without PackRat. **Pieces are not encrypted**: the first K contain the original bytes.

All numbers are little-endian. `piece = header (1024) · [block · CRC-32 of the block (4)] × stripes · copy of the header (1024)`

| offset | size | |
|---|---|---|
| 0 | 8 | `PACKRAT` 0x1A |
| 8 | 2 | version, 1 |
| 10 / 11 / 12 | 1 each | K, M, number of this piece (from 0) |
| 16 | 16 | set id: first 16 bytes of SHA-256(SHA-256 of the file · size · K · M · block size · name) |
| 32 | 8 | size of the file |
| 40 | 4 | block size (64 to 65536 when written by PackRat) |
| 48 | 32 | SHA-256 of the file |
| 80 | 8 | time of last change, Unix seconds |
| 88 | 2 + n | length and UTF-8 text of the file name |
| 1020 | 4 | CRC-32 of bytes 0 to 1019 |

- The file is cut into stripes of K blocks; the last stripe is filled up with zeros. Block j of a stripe goes to piece j (0 ≤ j < K).
- Piece i ≥ K holds, byte by byte, the sum over j of `data[j] × 1 / (i xor j)` in GF(2⁸) with the polynomial 0x11D (a Cauchy matrix, so every choice of K rows can be solved).
- Every block has its own CRC-32, so pieces may be damaged in different places: each stripe needs any K good blocks.

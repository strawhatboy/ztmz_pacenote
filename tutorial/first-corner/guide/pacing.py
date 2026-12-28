"""Shared timeline in seconds. Every boundary is also on the 60 fps frame grid."""

LEADS = (16.75, 3.65, 3.65, 4.30, 4.10, 4.50, 6.35, 4.75, 4.05, 4.95, 5.00, 8.95, 4.45)
LENGTHS = (38, 21, 21, 56.60, 24.15, 20, 20, 20, 22, 66, 30, 60, 54)
CLOSING = 5.25
STARTS, BODY = [], []
cursor = 0
for lead, length in zip(LEADS, LENGTHS, strict=True):
    STARTS.append(cursor)
    BODY.append(round(cursor + lead, 2))
    cursor = round(BODY[-1] + length, 2)
OUTRO = cursor
END = round(OUTRO + CLOSING, 2)

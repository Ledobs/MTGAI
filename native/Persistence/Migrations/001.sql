CREATE TABLE device(id TEXT PRIMARY KEY, last_sync TEXT, acknowledged INTEGER NOT NULL DEFAULT 0);
CREATE TABLE events(
    ordinal INTEGER PRIMARY KEY, id TEXT NOT NULL UNIQUE, origin TEXT NOT NULL,
    sequence INTEGER NOT NULL CHECK(sequence>0), payload TEXT NOT NULL, UNIQUE(origin, sequence)
);
CREATE TABLE copies(id TEXT PRIMARY KEY, name TEXT NOT NULL, set_code TEXT NOT NULL, number TEXT NOT NULL);
CREATE TABLE decks(id TEXT PRIMARY KEY, name TEXT NOT NULL);
CREATE TABLE assignments(
    deck TEXT NOT NULL REFERENCES decks, copy TEXT NOT NULL REFERENCES copies,
    PRIMARY KEY(deck, copy)
);
CREATE INDEX by_copy ON assignments(copy);
-- Concurrent moves remain visible until superseded by a causally later observation.
CREATE TABLE locations(
    event TEXT PRIMARY KEY REFERENCES events(id), copy TEXT NOT NULL REFERENCES copies,
    origin TEXT NOT NULL, sequence INTEGER NOT NULL, observed TEXT NOT NULL,
    label TEXT NOT NULL, deck TEXT REFERENCES decks
);
CREATE INDEX location_by_copy ON locations(copy);
PRAGMA user_version=1;

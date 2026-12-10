# Adds via_app (the GitHub App a comment was posted through, from REST) to each GraphQL comment,
# matched by comment id, and drops the id. A comment missing from the REST read, or matched more
# than once, gets "unknown", which the judge rejects (a comment added between the two reads
# triggers its own gate run anyway).
# Usage: jq -c --slurpfile rest rest.jsonl -f join_comments.jq gql.jsonl
. as $c
| [$rest[] | select(.id == $c.id)] as $m
| del(.id) + {via_app: (if ($m | length) == 1 then $m[0].via_app else "unknown" end)}

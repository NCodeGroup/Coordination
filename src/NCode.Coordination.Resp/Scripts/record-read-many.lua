-- Reads several records. ARGV[4] onward are the records' members, at most 64.
-- Returns {0, revision, value, ...}: for each member in order, its record's revision and value, or 0 and '' when the
-- key holds no record.
local reply = {0}
for i = 4, #ARGV do
  local record = find(ARGV[i])
  if record then
    reply[#reply + 1] = record[1]
    reply[#reply + 1] = record[3]
  else
    reply[#reply + 1] = 0
    reply[#reply + 1] = ''
  end
end
return reply

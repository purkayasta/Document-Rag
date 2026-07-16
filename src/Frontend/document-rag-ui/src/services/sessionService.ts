import { http, json } from "@/services/http";
import type { SessionListItemDto, SessionDetailDto, CreateSessionDto, RenameSessionDto } from "@/types";

export const sessionService = {
  list: (): Promise<SessionListItemDto[]> => http("/sessions"),
  create: (): Promise<CreateSessionDto> => http("/sessions", { method: "POST" }),
  get: (id: number): Promise<SessionDetailDto> => http(`/sessions/${id}`),
  rename: (id: number, title: string): Promise<RenameSessionDto> =>
    http(`/sessions/${id}`, { method: "PATCH", ...json({ title }) }),
  remove: (id: number): Promise<void> => http(`/sessions/${id}`, { method: "DELETE" }),
};

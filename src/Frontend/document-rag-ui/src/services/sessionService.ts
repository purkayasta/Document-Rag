import { http, json } from "@/services/http";
import type { SessionListItemDto, SessionDetailDto, CreateSessionDto, RenameSessionDto, PagedResult } from "@/types";

export const sessionService = {
  list: (page = 1, pageSize = 20): Promise<PagedResult<SessionListItemDto>> =>
    http(`/sessions?page=${page}&pageSize=${pageSize}`),
  create: (): Promise<CreateSessionDto> => http("/sessions", { method: "POST" }),
  get: (id: number): Promise<SessionDetailDto> => http(`/sessions/${id}`),
  rename: (id: number, title: string): Promise<RenameSessionDto> =>
    http(`/sessions/${id}`, { method: "PATCH", ...json({ title }) }),
  generateTitle: (id: number): Promise<RenameSessionDto> => http(`/sessions/${id}/title`, { method: "POST" }),
  remove: (id: number): Promise<void> => http(`/sessions/${id}`, { method: "DELETE" }),
};
